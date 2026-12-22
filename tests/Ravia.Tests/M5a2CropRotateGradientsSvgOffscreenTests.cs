using Ravia.Diagnostics;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Tests;

public sealed class M5a2CropRotateGradientsSvgOffscreenTests
{
    private const string TwoToneSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\">" +
        "<rect x=\"0\" y=\"0\" width=\"16\" height=\"32\" fill=\"#FF0000\"/>" +
        "<rect x=\"16\" y=\"0\" width=\"16\" height=\"32\" fill=\"#00FF00\"/>" +
        "</svg>";

    private sealed class OffscreenShowcaseComponent(ImageSource svgSource, ImageSource photoSource) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                Background = ColorToken.FromHexRgba(0x101010FFu),
            };
            _ = b.OpenRow(in root, selfId.Value, 1u);

            // Left half: Percent-sized <SvgImage> verifying synchronous layout-settle (zero Frame-1 placeholder!)
            Style leftStyle = Style.Default with
            {
                Width = Dimension.Percent(50f),
                Height = Dimension.Percent(100f),
                ImageFit = ImageFit.Fill,
            };
            _ = b.Image(in leftStyle, in svgSource, ImageFit.Fill, ColorToken.FromHexRgba(0xFFFF00FFu), selfId.Value, 2u);

            // Right half: Pre-staged photo cropped to right quadrant (blue) via ImageCrop
            Style rightStyle = Style.Default with
            {
                Width = Dimension.Percent(50f),
                Height = Dimension.Percent(100f),
                ImageFit = ImageFit.Cover,
            };
            ImageCrop crop = ImageCrop.FromFocal(1f, 0.5f, 2f);
            _ = b.Image(in rightStyle, in photoSource, in crop, ImageFit.Cover, ColorToken.FromHexRgba(0xFFFF00FFu), selfId.Value, 3u);

            b.CloseRow();
        }
    }

    [Fact]
    public void ImageCrop_And_GradientSpec_Helpers_Sanitize_And_Quantize()
    {
        ImageCrop aligned = ImageCrop.FromAlignment(1f, -1f, 2.5f);
        Assert.Equal(1f, aligned.FocalX, 3);
        Assert.Equal(0f, aligned.FocalY, 3);
        Assert.Equal(2.5f, aligned.Zoom, 3);
        Assert.False(aligned.HasSourceRect);

        ImageCrop withRect = aligned.WithSourceRect(0.25f, 0.25f, 0.5f, 0.5f);
        Assert.True(withRect.HasSourceRect);
        Assert.Equal(0.25f, withRect.SrcX, 3);
        Assert.Equal(0.5f, withRect.SrcW, 3);

        ImageCrop dirty = new ImageCrop(float.NaN, 5f, 0.1f, ImageCropFlags.HasSourceRect, -1f, 0.5f, 2f, 2f).Sanitize();
        Assert.Equal(0.5f, dirty.FocalX, 3);
        Assert.Equal(1f, dirty.FocalY, 3);
        Assert.Equal(1f, dirty.Zoom, 3);
        Assert.True(dirty.SrcX >= 0f && dirty.SrcX + dirty.SrcW <= 1.0001f);

        GradientSpec lin = GradientSpec.Linear(
            90f,
            ColorToken.FromHexRgba(0xFF0000FFu),
            ColorToken.FromHexRgba(0x00FF00FFu),
            ColorToken.FromHexRgba(0x0000FFFFu),
            0f,
            0.5f,
            1f);
        Assert.Equal(GradientKind.Linear, lin.Kind);
        Assert.Equal(3, lin.StopCount);
        Assert.True(lin.IsActive);
        Assert.Equal(MathF.PI * 0.5f, lin.Param0, 3);
        Assert.Equal(0f, lin.Param1, 3);

        GradientSpec rad = GradientSpec.Radial(
            ColorToken.FromTheme(ThemeColorId.Accent),
            ColorToken.Transparent);
        Assert.Equal(GradientKind.Radial, rad.Kind);
        Assert.Equal(2, rad.StopCount);
        Assert.True(rad.IsActive);
    }

    [Fact]
    public void StyleOverride_Fluent_AspectRatio_Rotation_NegativeScale_And_Gradient()
    {
        GradientSpec g = GradientSpec.Linear(45f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        StyleOverride a = StyleOverride.Empty
            .WithAspectRatio(21f / 9f)
            .WithRotationDegrees(45f)
            .WithScale(-1f, 2f)
            .WithGradient(in g);

        Assert.True(a.HasGradient);
        Assert.False(a.GradientCleared);
        Assert.True((a.Mask & StyleOverrideMask.Rotation) != 0);
        Assert.Equal(-1f, a.VisualEffect.ScaleX, 3);
        Assert.Equal(2f, a.VisualEffect.ScaleY, 3);
        Assert.Equal(MathF.PI / 4f, a.VisualEffect.RotationRadians, 4);
        Assert.Equal(21f / 9f, a.NodeExt.CustomAspectRatio, 3);

        // Preset aspect ratio clears CustomAspectRatio; WithoutGradient clears gradient.
        StyleOverride cleared = a.WithAspectRatio(AspectRatioPreset.Square).WithoutGradient();
        Assert.True(cleared.GradientCleared);
        Assert.Equal(AspectRatioPreset.Square, cleared.Values.AspectRatio);
        Assert.Equal(0, (int)(cleared.NodeExt.Flags & NodeExtFlags.HasCustomAspectRatio));

        // Merge preserves gradient and rotation.
        StyleOverride merged = StyleOverride.Merge(a, StyleOverride.Empty.WithOpacity(0.5f));
        Assert.Equal(0.5f, merged.VisualEffect.Opacity, 3);
        Assert.Equal(a.VisualEffect.RotationRadians, merged.VisualEffect.RotationRadians, 4);
        Assert.Equal(g, merged.Gradient);
    }

    [Fact]
    public void AnimationPool_Transitions_ChRotation_Smoothly()
    {
        var pool = new AnimationPool(32);
        var owner = new ComponentId(1, 1);
        Style s = Style.Default;
        VisualEffect fxStart = VisualEffect.Identity with { RotationRadians = 0f };
        bool hasFx = true;
        var spec = new TransitionSpec(TransitionProperty.Transform, durationSeconds: 0.2f, EasingCurve.Linear);
        ThemePalette palette = ThemePalettes.Light;

        pool.BeginFrame(1);
        pool.ApplyTransition(owner, 42u, ref s, ref fxStart, ref hasFx, in spec, in palette);
        Assert.Equal(0f, fxStart.RotationRadians, 4);

        // Target changes to +90 deg -> smoothly interpolates halfway at dt = 0.1s.
        VisualEffect fxTarget = VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f };
        pool.BeginFrame(2);
        pool.ApplyTransition(owner, 42u, ref s, ref fxTarget, ref hasFx, in spec, in palette);
        Assert.True(pool.HasActiveAnimations);
        Assert.Equal(0f, fxTarget.RotationRadians, 3);

        // AnimationPool clamps a single Step(dt) to 50ms max; two 50ms steps advance 100ms (50% of 200ms).
        _ = pool.Step(0.05f);
        _ = pool.Step(0.05f);
        VisualEffect fxMid = VisualEffect.Identity with { RotationRadians = MathF.PI * 0.5f };
        pool.BeginFrame(3);
        pool.ApplyTransition(owner, 42u, ref s, ref fxMid, ref hasFx, in spec, in palette);
        Assert.InRange(fxMid.RotationRadians, MathF.PI * 0.20f, MathF.PI * 0.30f);
    }

    [Fact]
    public void HitTester_Matches_Gpu_Under_NegativeScale_Flip_And_Sheared_Transform()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        InteractionSnapshot interaction = default;
        FrameBuilder b = arena.BeginFrame(200f, 100f, 1f, in interaction);

        // Parent container with scale-x-[-1] mirroring child across x=100.
        Style parentStyle = Style.Default with
        {
            Width = Dimension.Px(200f),
            Height = Dimension.Px(100f),
            Direction = FlexDirection.Row,
        };
        VisualEffect flipFx = VisualEffect.Identity with { ScaleX = -1f };
        b.AttachVisualEffect(ref parentStyle, in flipFx);
        _ = b.OpenRow(in parentStyle, 1u, 1u);

        // Child sits at local x in [0, 50] => mirrored screen x in [150, 200].
        Style childStyle = Style.Default with
        {
            Width = Dimension.Px(50f),
            Height = Dimension.Px(50f),
        };
        _ = b.Box(in childStyle, 1u, 99u, InteractionFlags.Clickable, 1);
        b.CloseRow();

        ctx.ComputeLayout(arena);

        // Local [0, 50] should MISS at x=25 and HIT at mirrored x=175!
        HitTestMatch miss = HitTester.HitTest(arena, 25f, 25f, InteractionFlags.Clickable);
        Assert.False(miss.Found);

        HitTestMatch hit = HitTester.HitTest(arena, 175f, 25f, InteractionFlags.Clickable);
        Assert.True(hit.Found);
        Assert.Equal(99u, hit.StableKey);

        // Part 2: Nested non-uniform scale (2.0, 0.5) on parent + 30 deg rotation on 24x24 child => true affine shear!
        // Matches Rust GPU test `m5a2_headless_gpu_nested_non_uniform_scale_and_rotation_shear` pixel-for-pixel:
        // (58, 30) and (6, 34) are INSIDE the sheared parallelogram; (58, 34) and (6, 30) are OUTSIDE!
        FrameBuilder b2 = arena.BeginFrame(64f, 64f, 1f, in interaction);
        Style shearParent = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
        VisualEffect pFx = VisualEffect.Identity with { ScaleX = 2f, ScaleY = 0.5f };
        b2.AttachVisualEffect(ref shearParent, in pFx);
        _ = b2.OpenBox(in shearParent, 1u, 1u);

        Style shearChild = Style.Default with
        {
            Width = Dimension.Px(24f),
            Height = Dimension.Px(24f),
            Margin = new Edges(20f, 0f, 0f, 20f),
        };
        VisualEffect cFx = VisualEffect.Identity with { RotationRadians = MathF.PI / 6f };
        b2.AttachVisualEffect(ref shearChild, in cFx);
        _ = b2.Box(in shearChild, 1u, 101u, InteractionFlags.Clickable, 1);
        b2.CloseBox();

        ctx.ComputeLayout(arena);
        Assert.True(HitTester.HitTest(arena, 32f, 32f, InteractionFlags.Clickable).Found);
        Assert.True(HitTester.HitTest(arena, 58f, 30f, InteractionFlags.Clickable).Found);
        Assert.False(HitTester.HitTest(arena, 58f, 34f, InteractionFlags.Clickable).Found);
        Assert.True(HitTester.HitTest(arena, 6f, 34f, InteractionFlags.Clickable).Found);
        Assert.False(HitTester.HitTest(arena, 6f, 30f, InteractionFlags.Clickable).Found);
    }

    [Fact]
    public void FrameArena_Memoization_Preserves_And_Remaps_ImageCrop_And_Gradient()
    {
        using var arena = new FrameArena();
        InteractionSnapshot interaction = default;

        // Frame 1: build root + child subtree with both ImageCrop and GradientSpec.
        FrameBuilder b1 = arena.BeginFrame(200f, 100f, 1f, in interaction);
        Style boxStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
        _ = b1.OpenBox(in boxStyle, 1u, 1u);
        uint n1 = b1.Box(in boxStyle, 1u, 10u);
        GradientSpec grad = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        ImageCrop crop = ImageCrop.FromFocal(0.8f, 0.2f, 2f);
        b1.AttachNodeVisuals(n1, 1.5f, hasCustomAspectRatio: true, in grad, hasGradient: true);
        Assert.True(b1.TryAttachImageCrop(n1, in crop));
        b1.CloseBox();
        uint prevGen = arena.ActiveGeneration;

        // Frame 2: copy memoized child subtree from previous half after emitting a leading sibling.
        FrameBuilder b2 = arena.BeginFrame(200f, 100f, 1f, in interaction);
        _ = b2.OpenBox(in boxStyle, 1u, 1u);
        _ = b2.Box(in boxStyle, 1u, 5u);
        Assert.True(b2.TryCopySubtreeFromPreviousHalf(prevGen, n1, 1u, 0u, 0u, out uint dstNode, out _));
        b2.CloseBox();
        Assert.Equal(2u, dstNode);
        Assert.Equal(1u, arena.ImageCropCount);
        Assert.Equal(1u, arena.GradientCount);
        Assert.Equal(1u, arena.NodeExtCount);

        NodeExt copiedExt = arena.ActiveNodeExts[0];
        Assert.Equal(1, copiedExt.ImageCropIndex);
        Assert.Equal(1, copiedExt.GradientIndex);
        Assert.Equal(1.5f, copiedExt.CustomAspectRatio, 3);
    }

    [Fact]
    public void Diagnostics_TailwindStylePatchParser_Tweaks_M5a2_Tokens_And_Wins_Over_Base_Class()
    {
        Assert.True(TailwindStylePatchParser.TryParseClasses(
            "aspect-[21/9] rotate-45 -scale-x-100 bg-gradient-to-r from-accent via-[#8B5CF6] to-danger",
            out StyleOverride parsed,
            out string? err));
        Assert.Null(err);
        Assert.Equal(21f / 9f, parsed.NodeExt.CustomAspectRatio, 3);
        Assert.Equal(MathF.PI / 4f, parsed.VisualEffect.RotationRadians, 4);
        Assert.Equal(-1f, parsed.VisualEffect.ScaleX, 3);
        Assert.True(parsed.HasGradient);
        Assert.False(parsed.GradientCleared);
        Assert.Equal(3, parsed.Gradient.StopCount);

        Assert.True(TailwindStylePatchParser.TryParseClasses("bg-none aspect-square", out StyleOverride clearPatch, out _));
        Assert.True(clearPatch.HasGradient);
        Assert.True(clearPatch.GradientCleared);
        Assert.Equal(AspectRatioPreset.Square, clearPatch.Values.AspectRatio);

        // Verify diagnostics gradient override wins over base Class AttachNodeVisuals!
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var compId = new ComponentId(1, 1);
        host.SetDiagnosticsStyleOverride(compId, 77u, in clearPatch);

        InteractionSnapshot interaction = default;
        FrameBuilder b = arena.BeginFrame(100f, 100f, 1f, in interaction, host);
        Style s = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
        uint nodeIdx = b.Box(in s, compId.Value, 77u);
        GradientSpec baseGrad = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        b.AttachNodeVisuals(nodeIdx, 2f, hasCustomAspectRatio: true, in baseGrad, hasGradient: true);

        // ClearPatch (bg-none + aspect-square) must have won over baseGrad + 2.0f!
        NodeExt ext = arena.ActiveNodeExts[arena.ActiveNodeExtIndices[(int)nodeIdx] - 1];
        Assert.Equal(0, ext.GradientIndex);
        Assert.Equal(0, (int)(ext.Flags & NodeExtFlags.HasCustomAspectRatio));
    }

    [Fact]
    public void OffscreenRenderer_Standalone_Resize_Preload_Component_Png_Jpeg_ZeroPlaceholder()
    {
        using RaviaOffscreenRenderer renderer = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 64, height: 32, dpiScale: 1f, theme: ThemePalettes.Light));

        // 2-half 32x32 raw RGBA8 photo: Left=Yellow, Right=Blue.
        byte[] photo = new byte[32 * 32 * 4];
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                int idx = (y * 32 + x) * 4;
                if (x < 16)
                {
                    photo[idx] = 255;
                    photo[idx + 1] = 255;
                    photo[idx + 2] = 0;
                    photo[idx + 3] = 255;
                }
                else
                {
                    photo[idx] = 0;
                    photo[idx + 1] = 0;
                    photo[idx + 2] = 255;
                    photo[idx + 3] = 255;
                }
            }
        }

        ImageHandle photoHandle = renderer.UploadDecodedRgba8(photo, 32, 32);
        Assert.True(photoHandle.IsValid);

        // Resize in-place to 128x64 and render component with Percent-sized SvgImage + cropped NativeHandle Image!
        renderer.Resize(128, 64, dpiScale: 2f);
        Assert.Equal(128u, renderer.PhysicalWidth);
        Assert.Equal(64u, renderer.PhysicalHeight);
        Assert.Equal(64f, renderer.LogicalWidth, 3);
        Assert.Equal(32f, renderer.LogicalHeight, 3);

        ImageSource svgSource = ImageSource.FromSvgMarkup("test:two-tone", TwoToneSvg);
        var page = new OffscreenShowcaseComponent(svgSource, ImageSource.FromHandle(photoHandle));

        byte[] rgba = new byte[renderer.RequiredRgba8ByteLength];
        RaviaRenderStats stats = renderer.RenderComponentToRgba8(page, rgba);
        Assert.True(stats.DrawCalls >= 1);

        // Left half of 128x64 (x in 0..64): TwoToneSvg (x in 0..32 Red, x in 32..64 Green) — NOT yellow placeholder!
        int pRed = ((32 * 128) + 12) * 4;
        int pGreen = ((32 * 128) + 48) * 4;
        int pBlue = ((32 * 128) + 96) * 4;
        Assert.True(rgba[pRed] > 220 && rgba[pRed + 1] < 30 && rgba[pRed + 2] < 30);
        Assert.True(rgba[pGreen + 1] > 220 && rgba[pGreen] < 30 && rgba[pGreen + 2] < 30);
        Assert.True(rgba[pBlue + 2] > 220 && rgba[pBlue] < 30 && rgba[pBlue + 1] < 30);

        // PNG and JPEG zero-LOH export + SaveToFile + CopyTo
        using RaviaEncodedImage png = renderer.RenderToPng((ref FrameBuilder b) =>
        {
            Style s = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) };
            uint n = b.Box(in s);
            GradientSpec g = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
            b.AttachNodeVisuals(n, 0f, false, in g, true);
        });
        Assert.Equal(RaviaImageFormat.Png, png.Format);
        Assert.True(png.ByteLength > 32);
        Assert.Equal((byte)0x89, png.AsSpan()[0]);

        using var ms = new MemoryStream();
        png.CopyTo(ms);
        Assert.Equal(png.ByteLength, (int)ms.Length);

        string tmpPath = Path.Combine(Path.GetTempPath(), $"ravia-m5a2-{Guid.NewGuid():N}.png");
        try
        {
            png.SaveToFile(tmpPath);
            Assert.Equal(png.ByteLength, (int)new FileInfo(tmpPath).Length);
        }
        finally
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }

        // Round-trip PNG via DecodeAndUploadSync + RasterizeSvgSync + JPEG export.
        ImageHandle redecoded = renderer.DecodeAndUploadSync(png.AsSpan());
        Assert.True(redecoded.IsValid);
        ImageHandle svgHandle = renderer.RasterizeSvgSync(TwoToneSvg, maxTargetPx: 128);
        Assert.True(svgHandle.IsValid);
        ImageHandle preloaded = renderer.PreloadImageSync(in svgSource, 128);
        Assert.True(preloaded.IsValid);

        using RaviaEncodedImage jpg = renderer.RenderToJpeg((ref FrameBuilder b) =>
        {
            Style s = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f), Background = ColorToken.FromHexRgba(0x224488FFu) };
            _ = b.Box(in s);
        }, quality: 88);
        Assert.Equal(RaviaImageFormat.Jpeg, jpg.Format);
        Assert.Equal((byte)0xFF, jpg.AsSpan()[0]);
        Assert.Equal((byte)0xD8, jpg.AsSpan()[1]);

        renderer.ReleaseImage(redecoded);
        renderer.ReleaseImage(svgHandle);
        renderer.ReleaseImage(photoHandle);
    }

    [Fact]
    public void SteadyState_M5a2_Gradients_Crops_Rotation_And_NativeHandle_Allocate_Zero_GC_Bytes()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);

        byte[] tiny = new byte[4 * 4 * 4];
        Array.Fill(tiny, (byte)255);
        ImageHandle handle = ctx.StageRawRgba8(tiny, 4, 4);
        ImageSource imgSrc = ImageSource.FromHandle(handle);
        GradientSpec grad = GradientSpec.Linear(135f, ColorToken.FromTheme(ThemeColorId.Accent), ColorToken.FromHexRgba(0xEC4899FFu));
        ImageCrop crop = ImageCrop.FromFocal(0.75f, 0.25f, 1.5f);
        ThemePalette palette = ThemePalettes.Light;
        byte[] outRgba = new byte[64 * 64 * 4];

        void RunOnce()
        {
            InteractionSnapshot interaction = default;
            FrameBuilder b = arena.BeginFrame(64f, 64f, 1f, in interaction);
            Style root = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            VisualEffect fx = VisualEffect.Identity with { RotationRadians = 0.25f, ScaleX = -1f };
            b.AttachVisualEffect(ref root, in fx);
            uint n = b.OpenBox(in root, 1u, 1u);
            b.AttachNodeVisuals(n, 16f / 9f, hasCustomAspectRatio: true, in grad, hasGradient: true);

            Style imgStyle = Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) };
            _ = b.Image(in imgStyle, in imgSrc, in crop, ImageFit.Cover, default, 1u, 2u);
            b.CloseBox();

            _ = headless.RenderFrame(ctx, arena, in palette, outRgba);
        }

        // Warmup
        RunOnce();
        RunOnce();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            RunOnce();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void SteadyState_Inline_SvgImage_Allocates_Zero_GC_Bytes()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var imageCache = new ImageCacheManager(ctx) { SynchronousMode = true };
        var host = new ComponentHost();
        host.AttachPlatformServices(ctx, clipboard: null, imageCache);

        ImageSource svgSrc = ImageSource.FromSvgMarkup("steady:svg:badge", TwoToneSvg);
        ThemePalette palette = ThemePalettes.Light;
        byte[] outRgba = new byte[64 * 64 * 4];

        uint frame = 0;

        void RunOnce()
        {
            frame++;
            InteractionSnapshot interaction = default;
            FrameBuilder b = arena.BeginFrame(64f, 64f, 1f, in interaction, host);
            Style imgStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            _ = b.Image(in imgStyle, in svgSrc, ImageFit.Contain, default, 1u, 1u);
            _ = headless.RenderFrame(ctx, arena, in palette, outRgba);
            host.ImageSlots.SyncFromLayout(arena, host, frame);
        }

        // Warmup until SVG is rasterized and cached at exact 64px physical target.
        RunOnce();
        RunOnce();
        RunOnce();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            RunOnce();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void ArenaOverlayCheckpoint_Restores_ImageCrop_And_Gradient_Counts()
    {
        using var arena = new FrameArena();
        InteractionSnapshot interaction = default;
        FrameBuilder b = arena.BeginFrame(100f, 100f, 1f, in interaction);
        Style boxStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) };
        uint baseNode = b.Box(in boxStyle, 1u, 1u);
        GradientSpec g1 = GradientSpec.Linear(90f, ColorToken.FromHexRgba(0xFF0000FFu), ColorToken.FromHexRgba(0x0000FFFFu));
        ImageCrop c1 = ImageCrop.FromFocal(0.25f, 0.75f, 2f);
        b.AttachNodeVisuals(baseNode, 1.5f, true, in g1, true);
        Assert.True(b.TryAttachImageCrop(baseNode, in c1));
        Assert.Equal(1u, arena.ImageCropCount);
        Assert.Equal(1u, arena.GradientCount);

        arena.BeginDiagnosticsOverlayPass(out FrameBuilder overlay, out ArenaOverlayCheckpoint cp);
        uint ovNode = overlay.Box(in boxStyle, 1u, 99u);
        GradientSpec g2 = GradientSpec.Radial(ColorToken.FromHexRgba(0x00FF00FFu), ColorToken.Transparent);
        ImageCrop c2 = ImageCrop.FromFocal(0.8f, 0.8f, 3f);
        overlay.AttachNodeVisuals(ovNode, 0f, false, in g2, true);
        Assert.True(overlay.TryAttachImageCrop(ovNode, in c2));
        Assert.Equal(2u, arena.ImageCropCount);
        Assert.Equal(2u, arena.GradientCount);

        arena.RestoreOverlayCheckpoint(in cp);
        Assert.Equal(1u, arena.ImageCropCount);
        Assert.Equal(1u, arena.GradientCount);
    }

    [Fact]
    public void AspectAuto_Clears_CustomAspectRatio_And_Triggers_Relayout()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        InteractionSnapshot interaction = default;

        // Frame 1: w=210, aspect-[21/9] -> h=90.
        FrameBuilder b1 = arena.BeginFrame(210f, 200f, 1f, in interaction);
        Style rootStyle = Style.Default with
        {
            Width = Dimension.Px(210f),
            Height = Dimension.Px(200f),
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.FlexStart,
        };
        _ = b1.OpenCol(in rootStyle, 1u, 1u);
        Style childStyle = Style.Default with { Width = Dimension.Px(210f) };
        uint c1 = b1.Box(in childStyle, 1u, 2u);
        Assert.True(b1.TryAttachCustomAspectRatio(c1, 21f / 9f));
        b1.CloseCol();
        ctx.ComputeLayout(arena);
        Assert.Equal(90f, arena.ActiveLayoutBoxes[1].Height, 1);

        // Frame 2: reset to aspect-auto (null) with explicit h=40 -> height resets cleanly to 40.
        FrameBuilder b2 = arena.BeginFrame(210f, 200f, 1f, in interaction);
        _ = b2.OpenCol(in rootStyle, 1u, 1u);
        Style childReset = Style.Default with { Width = Dimension.Px(210f), Height = Dimension.Px(40f) };
        uint c2 = b2.Box(in childReset, 1u, 2u);
        Assert.True(b2.TryAttachCustomAspectRatio(c2, null));
        b2.CloseCol();
        ctx.ComputeLayout(arena);
        Assert.Equal(40f, arena.ActiveLayoutBoxes[1].Height, 1);
    }

    [Fact]
    public void OffscreenRenderer_HighDpi_Preload_BestFit_AsymmetricSvg_FileExports_And_CropClear()
    {
        // Verify TryAttachImageCrop(node, ImageCrop.Default) clears an existing crop index back to 0.
        using (var arena = new FrameArena())
        {
            InteractionSnapshot interaction = default;
            FrameBuilder b = arena.BeginFrame(100f, 100f, 1f, in interaction);
            uint n = b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f) }, 1u, 1u);
            ImageCrop zoomed = ImageCrop.FromFocal(0.8f, 0.2f, 2f);
            Assert.True(b.TryAttachImageCrop(n, in zoomed));
            Assert.Equal(1, arena.ActiveNodeExts[arena.ActiveNodeExtIndices[(int)n] - 1].ImageCropIndex);
            ImageCrop identity = ImageCrop.Default;
            Assert.True(b.TryAttachImageCrop(n, in identity));
            Assert.Equal(0, arena.ActiveNodeExts[arena.ActiveNodeExtIndices[(int)n] - 1].ImageCropIndex);
        }

        // Verify > 2048px 300 DPI preload + best-fit hit at lower resolution + asymmetric SVG fit + file exports + ReleaseAllImages.
        using RaviaOffscreenRenderer renderer = RaviaOffscreenRenderer.CreateStandalone(64, 32);
        ImageSource svgSource = ImageSource.FromSvgMarkup("test:highdpi-svg", TwoToneSvg);
        ImageHandle hiDpi = renderer.PreloadImageSync(in svgSource, 2500);
        Assert.True(hiDpi.IsValid);
        ImageHandle bestFit = renderer.PreloadImageSync(in svgSource, 1024);
        Assert.True(bestFit.IsValid);
        Assert.Equal(hiDpi, bestFit);

        ImageHandle asymSvg = renderer.RasterizeSvgSync(TwoToneSvg, targetWidthPx: 200, targetHeightPx: 50);
        Assert.True(asymSvg.IsValid);

        var pngPage = new OffscreenShowcaseComponent(svgSource, ImageSource.FromHandle(asymSvg));
        var jpgPage = new OffscreenShowcaseComponent(svgSource, ImageSource.FromHandle(asymSvg));
        string pngPath = Path.Combine(Path.GetTempPath(), $"ravia-m5a2-comp-{Guid.NewGuid():N}.png");
        string jpgPath = Path.Combine(Path.GetTempPath(), $"ravia-m5a2-comp-{Guid.NewGuid():N}.jpg");
        try
        {
            renderer.RenderComponentToPngFile(pngPage, pngPath);
            renderer.RenderComponentToJpegFile(jpgPage, jpgPath, quality: 85);
            byte[] pngHead = File.ReadAllBytes(pngPath);
            byte[] jpgHead = File.ReadAllBytes(jpgPath);
            Assert.True(pngHead.Length > 32 && pngHead[0] == 0x89 && pngHead[1] == (byte)'P');
            Assert.True(jpgHead.Length > 32 && jpgHead[0] == 0xFF && jpgHead[1] == 0xD8);
        }
        finally
        {
            if (File.Exists(pngPath)) File.Delete(pngPath);
            if (File.Exists(jpgPath)) File.Delete(jpgPath);
        }

        renderer.ReleaseAllImages();
    }

    [Fact]
    public void Diagnostics_TailwindStylePatchParser_M5a2_Full_Token_Matrix_And_Validation()
    {
        string[] validSets =
        [
            "aspect-auto bg-gradient-to-t from-10% from-accent to-90% to-danger rotate-0 -scale-50",
            "aspect-video bg-gradient-to-tr from-accent via-50% via-surface to-danger -rotate-45 -scale-y-100",
            "aspect-4/3 bg-gradient-to-br from-accent to-danger rotate-[0.25turn] scale-x-150",
            "aspect-9/16 bg-gradient-to-b from-accent to-danger rotate-[1.5rad] scale-y-[-0.5]",
            "aspect-[1.618] bg-gradient-to-bl from-accent to-danger rotate-[100grad] scale-[1.25]",
            "bg-gradient-to-l from-accent to-danger",
            "bg-gradient-to-tl from-accent to-danger",
            "bg-gradient-[135deg] from-accent to-danger",
            "bg-radial from-accent via-surface to-danger",
            "bg-radial from-accent to-danger",
            "bg-none",
        ];

        foreach (string classes in validSets)
        {
            Assert.True(
                TailwindStylePatchParser.TryParseClasses(classes, out StyleOverride ov, out string? err),
                $"Expected valid diagnostics patch for '{classes}', got error: {err}");
            Assert.Null(err);
            Assert.True(ov.Mask != StyleOverrideMask.None || ov.HasGradient);
        }

        string[] invalidTokens =
        [
            "aspect-[0/1]",
            "aspect-[1/2/3]",
            "rotate-[bad]",
            "from-150%",
            "bg-gradient-[12px]",
        ];

        foreach (string bad in invalidTokens)
        {
            Assert.False(TailwindStylePatchParser.TryParseClasses(bad, out _, out string? err));
            Assert.NotNull(err);
        }
    }

    [Fact]
    public void M5a2_Primitives_FrameArena_ImageCacheSync_And_OffscreenRenderer_EdgeCases()
    {
        // GradientSpec & ImageCrop equality, hashing, 3-stop radial, and NaN sanitization
        GradientSpec r3a = GradientSpec.Radial(
            ColorToken.FromHexRgba(0xFF0000FFu),
            ColorToken.FromHexRgba(0x00FF00FFu),
            ColorToken.FromHexRgba(0x0000FFFFu),
            float.NaN,
            float.NaN,
            -1f,
            -1f,
            float.NaN,
            0.5f,
            1f);
        GradientSpec r3b = r3a;
        Assert.True(r3a.Equals(r3b));
        Assert.True(r3a.Equals((object)r3b));
        Assert.Equal(r3a.GetHashCode(), r3b.GetHashCode());
        Assert.False(r3a.Equals(GradientSpec.None));

        ImageCrop c1 = ImageCrop.FromFocal(0.25f, 0.75f, 2f).WithSourceRect(0.1f, 0.1f, 0.8f, 0.8f);
        ImageCrop c2 = c1;
        Assert.True(c1.Equals(c2));
        Assert.True(c1.Equals((object)c2));
        Assert.Equal(c1.GetHashCode(), c2.GetHashCode());
        Assert.True(ImageCrop.Default.IsDefault);
        Assert.False(c1.IsDefault);

        // FrameArena active/previous spans & TryGet helpers
        using (var arena = new FrameArena())
        {
            InteractionSnapshot interaction = default;
            FrameBuilder b = arena.BeginFrame(100f, 100f, 1f, in interaction);
            uint n = b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f) }, 1u, 1u);
            b.AttachNodeVisuals(n, 1.5f, true, in r3a, true);
            Assert.True(b.TryAttachImageCrop(n, in c1));
            Assert.Equal(1, arena.ActiveImageCrops.Length);
            Assert.Equal(1, arena.ActiveGradients.Length);
            Assert.True(arena.TryGetImageCrop(n, out ImageCrop gotCrop));
            Assert.Equal(c1, gotCrop);
            Assert.True(arena.TryGetGradient(n, out GradientSpec gotGrad));
            Assert.Equal(r3a, gotGrad);
            Assert.False(arena.TryGetImageCrop(999u, out _));
            Assert.False(arena.TryGetGradient(999u, out _));

            _ = arena.BeginFrame(100f, 100f, 1f, in interaction);
            Assert.Equal(1u, arena.PreviousImageCropCount);
            Assert.Equal(1u, arena.PreviousGradientCount);
        }

        // ImageCacheManager synchronous decode for Memory, File, NativeHandle, and failure guards
        using (var ctx = new RaviaGpuContext())
        using (var cache = new ImageCacheManager(ctx) { SynchronousMode = true })
        {
            ImageSource empty = default;
            Assert.False(cache.TryPreloadSync(in empty, 64, out _, out _));

            byte[] svgBytes = System.Text.Encoding.UTF8.GetBytes(TwoToneSvg);
            ImageSource memSrc = ImageSource.FromBytes("mem:svg", svgBytes);
            Assert.True(cache.TryPreloadSync(in memSrc, 64, out ImageHandle memHandle, out DecodedImageMetadata memMeta));
            Assert.True(memHandle.IsValid);
            Assert.Equal(32u, memMeta.NaturalWidth);

            ImageSource nativeSrc = ImageSource.FromHandle(memHandle);
            Assert.True(cache.TryPreloadSync(in nativeSrc, 64, out ImageHandle sameHandle, out _));
            Assert.Equal(memHandle, sameHandle);

            string tmpSvg = Path.Combine(Path.GetTempPath(), $"ravia-sync-{Guid.NewGuid():N}.svg");
            try
            {
                File.WriteAllText(tmpSvg, TwoToneSvg);
                ImageSource fileSrc = ImageSource.FromFile(tmpSvg);
                Assert.True(cache.TryPreloadSync(in fileSrc, 64, out ImageHandle fileHandle, out _));
                Assert.True(fileHandle.IsValid);
            }
            finally
            {
                if (File.Exists(tmpSvg)) File.Delete(tmpSvg);
            }

            ImageSource missingFile = ImageSource.FromFile(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.svg"));
            Assert.False(cache.TryPreloadSync(in missingFile, 64, out _, out _));
        }

        // RaviaOffscreenRenderer validation, RenderToRgba8, RenderToPngFile/JpegFile, RenderComponentToPng/Jpeg, Theme & disposal guards
        Assert.Throws<ArgumentNullException>(() => RaviaOffscreenRenderer.CreateShared(null!, 32, 32));
        Assert.Throws<ArgumentOutOfRangeException>(() => RaviaOffscreenRenderer.CreateStandalone(0, 32));

        RaviaOffscreenRenderer renderer = RaviaOffscreenRenderer.CreateStandalone(32, 32);
        renderer.SetTheme(ThemePalettes.Dark);

        byte[] rgbaOut = new byte[renderer.RequiredRgba8ByteLength];
        RaviaRenderStats s = renderer.RenderToRgba8((ref FrameBuilder b) =>
        {
            _ = b.Box(Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f), Background = ColorToken.FromTheme(ThemeColorId.Accent) });
        }, rgbaOut);
        Assert.True(s.DrawCalls >= 1);

        Assert.Throws<ArgumentException>(() => renderer.RenderToRgba8((ref FrameBuilder _) => { }, new byte[4]));
        Assert.Throws<RaviaNativeException>(() => renderer.RenderToJpeg((ref FrameBuilder _) => { }, quality: 0));

        ImageSource svgSrc = ImageSource.FromSvgMarkup("edge:svg", TwoToneSvg);
        using RaviaEncodedImage compPng = renderer.RenderComponentToPng(new OffscreenShowcaseComponent(svgSrc, svgSrc));
        Assert.True(compPng.ByteLength > 32);
        Assert.Equal(compPng.ByteLength, compPng.ToArray().Length);
        using RaviaEncodedImage compJpg = renderer.RenderComponentToJpeg(new OffscreenShowcaseComponent(svgSrc, svgSrc), quality: 80);
        Assert.True(compJpg.ByteLength > 32);

        // Exercise ImageSource.FromEmbedded failure guard + StyleOverride.WithRotationRadians/WithoutGradient
        ImageSource missingEmbedded = ImageSource.FromEmbedded(typeof(M5a2CropRotateGradientsSvgOffscreenTests).Assembly, "nonexistent.svg");
        using (var ctx2 = new RaviaGpuContext())
        using (var cache2 = new ImageCacheManager(ctx2) { SynchronousMode = true })
        {
            Assert.False(cache2.TryPreloadSync(in missingEmbedded, 64, out _, out _));
            ImageSource badSvg = ImageSource.FromSvgMarkup("bad:svg", "<svg><broken");
            Assert.False(cache2.TryPreloadSync(in badSvg, 64, out _, out _));
            ImageSource blankSvg = ImageSource.FromSvgMarkup("blank:svg", "   ");
            Assert.False(cache2.TryPreloadSync(in blankSvg, 64, out _, out _));
        }

        StyleOverride rotRad = StyleOverride.Empty.WithRotationRadians(1.25f).WithScaleX(-1f).WithScaleY(0.5f).WithoutGradient();
        Assert.Equal(1.25f, rotRad.VisualEffect.RotationRadians, 3);
        Assert.True(rotRad.GradientCleared);
        Assert.True(r3a == r3b);
        Assert.True(r3a != GradientSpec.None);
        Assert.True(c1 == c2);
        Assert.True(c1 != ImageCrop.Default);

        // Exercise FrameBuilder.M5a2 / FrameBuilderState.M5a2 direct helpers & OOB/clear paths
        using (var arena2 = new FrameArena())
        {
            InteractionSnapshot inter = default;
            FrameBuilder fb = arena2.BeginFrame(100f, 100f, 1f, in inter);
            uint n2 = fb.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(40f) }, 1u, 1u);
            Assert.True(fb.TryAttachGradient(n2, in r3a));
            Assert.True(fb.TryAttachGradient(n2, in GradientSpec.None));
            Assert.False(fb.TryAttachGradient(999u, in r3a));
            Assert.False(fb.TryAttachImageCrop(999u, in c1));
            Assert.False(fb.TryAttachCustomAspectRatio(999u, 1.5f));
            fb.AttachNodeVisuals(n2, 0f, false, in GradientSpec.None, false, true);
        }

        // Exercise ImageCacheManager.Sync exact hit, 0-byte file, and unsupported Uri kind
        using (var ctx3 = new RaviaGpuContext())
        using (var cache3 = new ImageCacheManager(ctx3) { SynchronousMode = true })
        {
            Assert.True(cache3.TryPreloadSync(in svgSrc, 64, out ImageHandle h1, out _));
            Assert.True(cache3.TryPreloadSync(in svgSrc, 64, out ImageHandle h2, out _));
            Assert.Equal(h1, h2);
            ImageSource uriSrc = ImageSource.FromUri("https://example.invalid/test.png");
            Assert.False(cache3.TryPreloadSync(in uriSrc, 64, out _, out _));
            string emptyFile = Path.Combine(Path.GetTempPath(), $"ravia-empty-{Guid.NewGuid():N}.svg");
            try
            {
                File.WriteAllBytes(emptyFile, []);
                ImageSource emptyFileSrc = ImageSource.FromFile(emptyFile);
                Assert.False(cache3.TryPreloadSync(in emptyFileSrc, 64, out _, out _));
            }
            finally
            {
                if (File.Exists(emptyFile)) File.Delete(emptyFile);
            }
        }

        // Exercise RaviaOffscreenRenderer staging & RaviaEncodedImage guards
        Assert.Throws<RaviaNativeException>(() => renderer.UploadDecodedRgba8([], 0, 4));
        Assert.Throws<RaviaNativeException>(() => renderer.UploadDecodedRgba8(new byte[4], 4, 4));
        Assert.Throws<RaviaNativeException>(() => renderer.DecodeAndUploadSync([]));
        Assert.Throws<RaviaNativeException>(() => renderer.DecodeAndUploadSync("not-an-image"u8));
        Assert.Throws<ArgumentException>(() => renderer.RasterizeSvgSync("   ", 64));
        Assert.Throws<RaviaNativeException>(() => renderer.RasterizeSvgSync("<svg><broken", 64));
        Assert.Throws<RaviaNativeException>(() => renderer.RasterizeSvgSync("<svg><broken", 64, 32));
        ImageSource emptySrc = default;
        Assert.Throws<RaviaNativeException>(() => renderer.PreloadImageSync(in emptySrc, 64));
        Assert.Throws<RaviaNativeException>(() => renderer.Resize(0, 32));
        Assert.Throws<ArgumentNullException>(() => compPng.CopyTo(null!));
        Assert.Throws<ArgumentException>(() => compPng.SaveToFile("   "));

        string fPng = Path.Combine(Path.GetTempPath(), $"ravia-raw-{Guid.NewGuid():N}.png");
        string fJpg = Path.Combine(Path.GetTempPath(), $"ravia-raw-{Guid.NewGuid():N}.jpg");
        try
        {
            using (RaviaEncodedImage rawPng = renderer.RenderToPng((ref FrameBuilder b) => { _ = b.Box(Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) }); }))
            {
                rawPng.SaveToFile(fPng);
            }

            using (RaviaEncodedImage rawJpg = renderer.RenderToJpeg((ref FrameBuilder b) => { _ = b.Box(Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) }); }, quality: 85))
            {
                rawJpg.SaveToFile(fJpg);
            }

            Assert.True(File.Exists(fPng) && new FileInfo(fPng).Length > 32);
            Assert.True(File.Exists(fJpg) && new FileInfo(fJpg).Length > 32);
        }
        finally
        {
            if (File.Exists(fPng)) File.Delete(fPng);
            if (File.Exists(fJpg)) File.Delete(fJpg);
        }

        renderer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => renderer.Resize(64, 64));
    }
}
