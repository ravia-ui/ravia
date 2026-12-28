using System.Text;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane A5a (<c>M12a.1</c>) Must-Fail #1–#4 and regression tests covering:
/// 60-frame 0 B steady-state GC &amp; 0.0% idle CPU, mid-frame glyph shelf growth UV re-emission +
/// max-dim overflow recovery, color emoji tier 1 + stroked/filled <c>&lt;Icon&gt;</c> +
/// <c>RegisterFontFamily</c>, BlurHash/ThumbHash/Auto natural sizing/focal crop/dual-quad cross-fade/
/// reduced-motion/warm-hit skip/async failure non-retry, multi-batch standalone <c>@group(1)</c>
/// theme replay, current-frame LRU pinning, eviction dirtying, disposal order, and multiline text metrics.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW5aAtlasAndImageTests
{
    private const string ValidThumbHash = "1QcSHQRnh493V4dIh4eXh1h4kJUI";
    private const string ValidBlurHash = "LEHV6nWB2yk8pyo0adR*.7kCMdnj";

    private const string SimpleBadgeSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 48 48'>" +
        "<rect x='4' y='4' width='40' height='40' rx='8' fill='#2563eb' />" +
        "<circle cx='24' cy='24' r='10' fill='#ffffff' />" +
        "</svg>";

    private static readonly byte[] TinyPng64x32 =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x40, 0x00, 0x00, 0x00, 0x20,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
    ];

    private static byte[] MakePngHeader(uint w, uint h)
    {
        byte[] buf = new byte[32];
        TinyPng64x32.CopyTo(buf, 0);
        buf[16] = (byte)(w >> 24);
        buf[17] = (byte)(w >> 16);
        buf[18] = (byte)(w >> 8);
        buf[19] = (byte)w;
        buf[20] = (byte)(h >> 24);
        buf[21] = (byte)(h >> 16);
        buf[22] = (byte)(h >> 8);
        buf[23] = (byte)h;
        return buf;
    }

    private sealed class SteadyStateRichComponent : RaviaComponent
    {
        private readonly ImageSource _svgSource = ImageSource.FromSvgMarkup("a5a:steady-svg", SimpleBadgeSvg);
        private int _tick;

        public void BumpTick()
        {
            _tick++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style title = Style.Default with
            {
                FontSize = 16f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            b.Text(in title, "Ravia WebGPU 日本語 🚀"u8, selfId.Value, 2u);

            Style iconStyle = Style.Default with
            {
                Width = Dimension.Px(20f),
                Height = Dimension.Px(20f),
                TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            b.Icon(in iconStyle, RaviaIcon.Star, componentId: selfId.Value, stableKey: 3u);
            b.Icon(in iconStyle, RaviaIcon.Play, componentId: selfId.Value, stableKey: 4u);

            Style imgStyle = Style.Default with
            {
                Width = Dimension.Px(48f),
                Height = Dimension.Px(48f),
                BorderRadius = Corners.All(8f),
            };
            b.Image(in imgStyle, in _svgSource, componentId: selfId.Value, stableKey: 5u);

            Style sub = Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            b.Text(in sub, $"Frame {_tick}", selfId.Value, 6u);

            b.CloseCol();
        }
    }

    private sealed class SequentialGlyphCorpusComponent : RaviaComponent
    {
        private byte[] _utf8 = "Hello"u8.ToArray();

        public void SetCorpus(string text)
        {
            _utf8 = Encoding.UTF8.GetBytes(text);
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(800f),
                Height = Dimension.Px(600f),
            };
            b.OpenCol(in root, selfId.Value, 1u);
            Style txt = Style.Default with
            {
                Width = Dimension.Px(780f),
                FontSize = 18f,
                TextColor = ColorToken.FromHexRgba(0xFFFFFFFFu),
            };
            b.Text(in txt, _utf8, selfId.Value, 2u);
            b.CloseCol();
        }
    }

    private sealed class EmojiIconFontComponent : RaviaComponent
    {
        public ushort CustomFamilyId { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(240f),
                GapRow = 6f,
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style textStyle = Style.Default with
            {
                FontSize = 18f,
                TextColor = ColorToken.FromHexRgba(0xFFFFFFFFu),
            };
            uint textNode = b.Text(in textStyle, "Hi 👨‍👩‍👧‍👦 🚀"u8, selfId.Value, 2u);
            var ext = new NodeExt { FontFamilyId = CustomFamilyId };
            _ = b.TryAttachNodeExt(textNode, in ext);

            Style iconStyle = Style.Default with
            {
                Width = Dimension.Px(24f),
                Height = Dimension.Px(24f),
                TextColor = ColorToken.FromHexRgba(0x38BDF8FFu),
            };
            b.Icon(in iconStyle, RaviaIcon.Star, componentId: selfId.Value, stableKey: 3u);
            b.Icon(in iconStyle, RaviaIcon.Play, componentId: selfId.Value, stableKey: 4u);
            b.CloseCol();
        }
    }

    private sealed class BlurHashAutoCropAndFailComponent : RaviaComponent
    {
        private readonly ImageSource _autoPng = ImageSource.FromBytes("a5a:auto-64x32", TinyPng64x32);
        private readonly ImageSource _failPng = ImageSource.FromBytes("a5a:fail-png", MakePngHeader(120u, 80u));
        private readonly ImageSource _cropSvg = ImageSource.FromSvgMarkup("a5a:crop-svg", SimpleBadgeSvg);
        private readonly ImageSource _reducedMotionPng = ImageSource.FromBytes("a5a:rm-png", MakePngHeader(96u, 48u));
        public int TransitionMs { get; set; } = 250;
        public bool ShowWarmDuplicate { get; set; }
        public bool ShowReducedMotionFresh { get; set; }
        public int ErrorEvents { get; private set; }
        public int RenderCount { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                AlignItems = AlignItems.FlexStart,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                GapRow = 8f,
            };
            b.OpenCol(in root, selfId.Value, 1u);

            // Auto-sized image with BlurHash + TransitionMs cross-fade.
            Style autoStyle = Style.Default with { ImageFit = ImageFit.Cover };
            b.Image(
                in autoStyle,
                in _autoPng,
                componentId: selfId.Value,
                stableKey: 10u,
                blurHash: ValidBlurHash,
                transitionMs: TransitionMs);

            // Focal-cropped synchronous SVG image (0.8, 0.2, zoom 2.0).
            Style cropStyle = Style.Default with
            {
                Width = Dimension.Px(100f),
                Height = Dimension.Px(100f),
                ImageFit = ImageFit.Cover,
            };
            ImageCrop focal = ImageCrop.FromFocal(0.8f, 0.2f, 2f);
            b.Image(in cropStyle, in _cropSvg, in focal, componentId: selfId.Value, stableKey: 11u);

            // Failing async image with ThumbHash placeholder + error event handler.
            Style failStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(80f),
            };
            b.Image(
                in failStyle,
                in _failPng,
                componentId: selfId.Value,
                stableKey: 12u,
                eventSlotId: 2,
                thumbHash: ValidThumbHash,
                transitionMs: 0);

            if (ShowWarmDuplicate)
            {
                // Mounting a new slot against already warm-cached _autoPng must skip cross-fade!
                b.Image(
                    in autoStyle,
                    in _autoPng,
                    componentId: selfId.Value,
                    stableKey: 13u,
                    blurHash: ValidBlurHash,
                    transitionMs: 250);
            }

            if (ShowReducedMotionFresh)
            {
                // Fresh async image under PrefersReducedMotion=true must suppress cross-fade!
                b.Image(
                    in failStyle,
                    in _reducedMotionPng,
                    componentId: selfId.Value,
                    stableKey: 14u,
                    blurHash: ValidBlurHash,
                    transitionMs: 250);
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 2 && e.Kind == UiEventKind.ImageError)
            {
                ErrorEvents++;
            }
        }
    }

    private sealed class MultiBatchStandaloneComponent : RaviaComponent
    {
        private readonly ImageSource _imgA = ImageSource.FromBytes("a5a:standalone-a", MakePngHeader(600u, 600u));
        private readonly ImageSource _imgB = ImageSource.FromBytes("a5a:standalone-b", MakePngHeader(600u, 600u));
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(640f),
                Height = Dimension.Px(320f),
                GapColumn = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenRow(in root, selfId.Value, 1u);

            Style imgStyle = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(200f),
            };
            b.Image(in imgStyle, in _imgA, componentId: selfId.Value, stableKey: 2u);
            b.Box(
                Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(40f), Background = ColorToken.FromTheme(ThemeColorId.Accent) },
                selfId.Value,
                3u);
            b.Image(in imgStyle, in _imgB, componentId: selfId.Value, stableKey: 4u);

            b.CloseRow();
        }
    }

    private sealed class PercentWarmImageComponent : RaviaComponent
    {
        private readonly ImageSource _svgSource = ImageSource.FromSvgMarkup("a5a:percent-svg", SimpleBadgeSvg);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            Style imgStyle = Style.Default with
            {
                Width = Dimension.Percent(50f),
                Height = Dimension.Px(96f),
            };
            b.Image(in imgStyle, in _svgSource, componentId: selfId.Value, stableKey: 2u);
            b.CloseCol();
        }
    }

    [Fact]
    public async Task MustFail01_SteadyState60Frames_AllocatesZeroBytes_AndZeroIdleCpu()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        host.ImageCache.SynchronousMode = true;

        Assert.True(await host.InitializeAsync("ravia-canvas", 800f, 600f, 2f));
        var root = new SteadyStateRichComponent();
        host.MountRoot(root);

        for (int i = 0; i < 12; i++)
        {
            root.BumpTick();
            Assert.True(host.RenderFrame());
        }

        Assert.False(host.NeedsFrame);
        int submittedBeforeIdle = backend.SubmittedFrameCount;
        Assert.False(host.RenderFrame());
        Assert.Equal(submittedBeforeIdle, backend.SubmittedFrameCount);

        int rasterizationsBefore = host.GlyphCache.TotalRasterizations;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 60; f++)
        {
            root.BumpTick();
            bool submitted = host.RenderFrame();
            if (!submitted)
            {
                Assert.Fail("Expected dirty frame to submit.");
            }
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, delta);
        Assert.Equal(rasterizationsBefore, host.GlyphCache.TotalRasterizations);
        Assert.True(host.Emitter.GlyphInstanceCount > 0);
        Assert.True(host.Emitter.ImageInstanceCount > 0);
    }

    [Fact]
    public async Task MustFail02_GlyphAtlasGrowth_ReEmitsConsistent256Uvs_AndOverflowRecoversViaGenerationBump()
    {
        var opts = new WebGpuAtlasOptions
        {
            InitialGlyphAtlasDimension = 128,
            MaxGlyphAtlasDimension = 256,
            MaxCachedGlyphEntries = 4096,
        };
        using var backend = new MockWebGpuBackend(opts);
        using var host = new RaviaWebGpuHost(backend, atlasOptions: opts);
        Assert.True(await host.InitializeAsync("ravia-canvas", 800f, 600f, 1f));

        var comp = new SequentialGlyphCorpusComponent();
        host.MountRoot(comp);

        // Phase A: grow 128 -> 256 mid-frame without bumping generation.
        // Verify that the VERY FIRST emitted frame after growth re-emits ALL earlier glyphs against 256 (no stale 2x UVs!).
        var growthBuilder = new StringBuilder();
        for (int cp = 0x0021; cp <= 0x00B0; cp++)
        {
            growthBuilder.Append((char)cp);
        }

        comp.SetCorpus(growthBuilder.ToString());
        Assert.True(host.RenderFrame());

        WebGpuAtlasMetrics afterGrowth = host.GetAtlasMetrics();
        Assert.Equal(256, afterGrowth.GlyphAtlasWidthPx);
        Assert.Equal(1u, afterGrowth.GlyphAtlasGeneration);
        Assert.Equal(256f, host.Emitter.Viewport.AtlasWidthPx);

        // Verify the first glyph '!' (packed at (1, 1) in original 128x128 quadrant) has U0 == 1/256 (NOT stale 1/128!).
        bool sawFirstGlyph = false;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph)
            {
                if (!sawFirstGlyph)
                {
                    sawFirstGlyph = true;
                    Assert.True(inst.RadiiOrUv2 <= 0.25f, $"Expected post-growth glyph U1 normalized to 256 (<= 0.25), got {inst.RadiiOrUv2}");
                }

                Assert.InRange(inst.RadiiOrUv0, 0f, 1f);
                Assert.InRange(inst.RadiiOrUv2, inst.RadiiOrUv0, 1f);
            }
        }

        Assert.True(sawFirstGlyph);

        int rastAfterGrowth = afterGrowth.TotalGlyphRasterizations;
        host.Components.MarkComponentDirty(host.Components.RootId);
        Assert.True(host.RenderFrame());
        Assert.Equal(rastAfterGrowth, host.GetAtlasMetrics().TotalGlyphRasterizations);

        // Phase B: overflow 256x256 max dimension -> generation bumps & frame UVs stay valid.
        var overflowBuilder = new StringBuilder();
        for (int cp = 0x0100; cp <= 0x0500; cp++)
        {
            overflowBuilder.Append((char)cp);
        }

        comp.SetCorpus(overflowBuilder.ToString());
        Assert.True(host.RenderFrame());

        WebGpuAtlasMetrics afterOverflow = host.GetAtlasMetrics();
        Assert.True(afterOverflow.GlyphAtlasGeneration >= 2u, $"Expected generation >= 2, got {afterOverflow.GlyphAtlasGeneration}");

        int glyphCount = 0;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph)
            {
                glyphCount++;
                Assert.InRange(inst.RadiiOrUv0, 0f, 1f);
                Assert.InRange(inst.RadiiOrUv1, 0f, 1f);
                Assert.InRange(inst.RadiiOrUv2, inst.RadiiOrUv0, 1f);
                Assert.InRange(inst.RadiiOrUv3, inst.RadiiOrUv1, 1f);
                Assert.True(inst.RectWidth > 0f && inst.RectHeight > 0f);
            }
        }

        Assert.True(glyphCount > 0);
    }

    [Fact]
    public async Task MustFail03_ColorEmojiTier1_StrokedAndFilledIcons_AndRegisterFontFamily()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 400f, 240f, 2f));

        ushort interId = host.RegisterFontFamily("Inter", "\"Inter\", system-ui, sans-serif");
        Assert.NotEqual(RaviaFontRegistry.InheritFamilyId, interId);
        Assert.True(backend.TryGetRegisteredFontFamily(interId, out string? registeredStack));
        Assert.Equal("\"Inter\", system-ui, sans-serif", registeredStack);

        var comp = new EmojiIconFontComponent { CustomFamilyId = interId };
        host.MountRoot(comp);

        int monoGlyphCount = 0;
        int colorEmojiCount = 0;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph)
            {
                uint tier = (inst.PackedMeta >> 24) & 0xFFu;
                if (tier == 1u) colorEmojiCount++;
                else if (tier == 0u) monoGlyphCount++;
            }
        }

        Assert.True(colorEmojiCount >= 2, $"Expected >= 2 color emoji instances (tier 1), got {colorEmojiCount}");
        Assert.True(monoGlyphCount >= 4, $"Expected >= 4 monochrome glyph/icon instances (tier 0), got {monoGlyphCount}");
        Assert.True(backend.SawStrokedIcon);
        Assert.True(backend.SawFilledIcon);
    }

    [Fact]
    public async Task MustFail03b_Images_BlurHash_AutoNaturalSize_FocalCrop_Crossfade_ReducedMotion_AndAsyncFailure()
    {
        using var backend = new MockWebGpuBackend();
        backend.DeferAsyncImageDecodes = true;

        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-canvas", 400f, 300f, 1f));

        var comp = new BlurHashAutoCropAndFailComponent { TransitionMs = 250 };
        host.MountRoot(comp);

        // Wait for background probes (autoPng + failPng + cropSvg) to complete, then stage on UI thread.
        Assert.True(SpinWait.SpinUntil(() => host.ImageCache.PendingDecodeCount == 0 && host.ImageCache.HasPendingCompletions, TimeSpan.FromSeconds(2)));
        Assert.True(host.RenderFrame());

        // Complete autoPng (64x32) successfully, then FAIL failPng (120x80), independent of worker-pool order!
        Assert.True(backend.CompleteAsyncDecodeByDimensions(64u, 32u, success: true));
        Assert.True(backend.CompleteAsyncDecodeByDimensions(120u, 80u, success: false));
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame(deltaTimeSeconds: 0.05f));

        // 1. Auto-sized 64x32 PNG resolves natural 2:1 dimensions (64x32 at 1x DPI).
        LayoutBox autoBox = FindBoxByKey(host.Arena.ActiveNodes, host.Arena.ActiveLayoutBoxes, 10u);
        Assert.Equal(64f, autoBox.Width, 0.5f);
        Assert.Equal(32f, autoBox.Height, 0.5f);

        // 2. Focal crop (0.8, 0.2, zoom 2.0) on synchronous SVG produces zoomed AND shifted UV window!
        bool sawFocalCropUv = false;
        int imageQuadCountMidFade = 0;
        int autoPngQuadCount = 0;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindImage)
            {
                imageQuadCountMidFade++;
                if (MathF.Abs(inst.RectX - autoBox.X) < 0.5f &&
                    MathF.Abs(inst.RectY - autoBox.Y) < 0.5f &&
                    MathF.Abs(inst.RectWidth - autoBox.Width) < 0.5f &&
                    MathF.Abs(inst.RectHeight - autoBox.Height) < 0.5f)
                {
                    autoPngQuadCount++;
                }

                if (inst.RectWidth >= 99f && inst.RectHeight >= 99f)
                {
                    // Shelf-packed SVG at (TexX, TexY) with 48x48 texels: 2x zoom cuts UV span in half,
                    // and focal (0.8, 0.2) shifts U0 right of texel left edge while keeping V0 near top edge!
                    float uvW = inst.RadiiOrUv2 - inst.RadiiOrUv0;
                    float uvH = inst.RadiiOrUv3 - inst.RadiiOrUv1;
                    float fullSpan = 48f / 2048f;
                    Assert.True(uvW > 0f && uvW < fullSpan * 0.65f, $"Expected 2x focal-cropped UV width, got {uvW}");
                    Assert.True(uvH > 0f && uvH < fullSpan * 0.65f, $"Expected 2x focal-cropped UV height, got {uvH}");
                    Assert.True(inst.RadiiOrUv0 > (1f / 2048f), $"Expected focalX=0.8 to shift U0 right, got {inst.RadiiOrUv0}");
                    Assert.True(inst.RadiiOrUv1 < inst.RadiiOrUv0, $"Expected focalY=0.2 to keep V0 near top relative to shifted U0");
                    sawFocalCropUv = true;
                }
            }
        }

        Assert.True(sawFocalCropUv, "Expected focal-cropped SVG image instance.");
        // Exact dual-quad cross-fade check: 2 quads for autoPng (BlurHash underlay + incoming foreground) + 1 for cropSvg + 1 for failPng ThumbHash placeholder == 4.
        Assert.Equal(2, autoPngQuadCount);
        Assert.Equal(4, imageQuadCountMidFade);
        Assert.True(host.Components.Animations.HasActiveAnimations);

        // 3. Step cross-fade to completion -> failed async image MUST NOT infinitely re-queue (0% idle CPU!).
        for (int t = 0; t < 20 && host.NeedsFrame; t++)
        {
            Assert.True(host.RenderFrame(deltaTimeSeconds: 1f / 30f));
        }

        Assert.False(host.NeedsFrame);
        Assert.Equal(0, backend.PendingAsyncDecodeCount);
        Assert.True(comp.ErrorEvents >= 1, $"Expected ImageError dispatched for failed async decode, got {comp.ErrorEvents}");

        // 4. Warm LRU hit skips cross-fade (mounting new TransitionMs=250 slot against warm _autoPng starts 0 animations!).
        comp.ShowWarmDuplicate = true;
        comp.TriggerRender();
        Assert.True(host.RenderFrame());
        Assert.False(host.Components.Animations.HasActiveAnimations);

        // 5. PrefersReducedMotion=true set BEFORE triggering a fresh TransitionMs=250 async load suppresses cross-fade!
        Assert.True(host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true)));
        Assert.True(host.RenderFrame());
        comp.ShowReducedMotionFresh = true;
        comp.TriggerRender();
        Assert.True(host.RenderFrame());
        Assert.True(SpinWait.SpinUntil(() => host.ImageCache.PendingDecodeCount == 0 && host.ImageCache.HasPendingCompletions, TimeSpan.FromSeconds(2)));
        Assert.True(host.RenderFrame());
        Assert.True(backend.CompleteNextAsyncDecode(success: true));
        Assert.True(host.RenderFrame());
        Assert.False(host.Components.Animations.HasActiveAnimations);

        // 6. FreeDecoded with unconsumed JsStagingBitmapId queues and drains ReleaseStagedBitmap cleanly!
        Span<byte> desc = stackalloc byte[WebGpuImageTable.DecodedBitmapDescriptorBytes];
        WebGpuImageTable.WriteDecodedBitmapDescriptor(desc, jsStagingBitmapId: 77u, naturalWidth: 64u, naturalHeight: 64u, decodedWidth: 64u, decodedHeight: 64u);
        Assert.True(host.Images.TryDecodeOffThread(desc, 128u, out nint stagedPtr, out _));
        host.Images.FreeDecoded(stagedPtr);
        Span<ImageHandle> ignoredEvict = stackalloc ImageHandle[4];
        _ = host.Images.DrainEvictedImages(ignoredEvict);
        Assert.Equal(1, backend.ReleasedStagedBitmapCount);

        // 7. Standard lossy 'VP8 ' WebP dimension probing (RFC 6386 start code 0x9D 0x01 0x2A).
        byte[] lossyWebP = new byte[30];
        "RIFF"u8.CopyTo(lossyWebP.AsSpan(0, 4));
        "WEBPVP8 "u8.CopyTo(lossyWebP.AsSpan(8, 8));
        lossyWebP[23] = 0x9D;
        lossyWebP[24] = 0x01;
        lossyWebP[25] = 0x2A;
        lossyWebP[26] = 0x40;
        lossyWebP[27] = 0x01; // 320
        lossyWebP[28] = 0xF0;
        lossyWebP[29] = 0x00; // 240
        Assert.True(host.Images.TryDecodeOffThread(lossyWebP, 512u, out nint vp8Ptr, out DecodedImageMetadata vp8Meta));
        Assert.Equal(320u, vp8Meta.NaturalWidth);
        Assert.Equal(240u, vp8Meta.NaturalHeight);
        host.Images.FreeDecoded(vp8Ptr);

        // 8. Stale async generation completion is ignored cleanly without overwriting slot or corrupting state.
        Assert.True(host.Images.TryDecodeOffThread(TinyPng64x32, 128u, out nint stalePtr, out _));
        Assert.True(host.Images.TryStageOnUiThread(stalePtr, out ImageHandle staleHandle));
        host.Images.ReleaseImage(staleHandle);
        Assert.True(backend.CompleteNextAsyncDecode(success: true));
        Assert.False(host.Images.TryResolveForRender(staleHandle, 1u, out _));
    }

    [Fact]
    public async Task MustFail04_MultiBatchStandalone_CurrentFramePinning_EvictionDirtying_AndDisposeOrder()
    {
        var opts = new WebGpuAtlasOptions
        {
            StandaloneImageThresholdPx = 128,
            MaxStandaloneImageCount = 3,
            MaxStandaloneImageVramBytes = 5L * 1024L * 1024L,
        };
        using var backend = new MockWebGpuBackend(opts);
        bool releasedBeforeBackendDispose = false;
        int releaseCallbacks = 0;
        backend.OnReleaseImageTexture = _ =>
        {
            releaseCallbacks++;
            if (!backend.IsDisposed)
            {
                releasedBeforeBackendDispose = true;
            }
        };

        using (var host = new RaviaWebGpuHost(backend, atlasOptions: opts))
        {
            host.ImageCache.SynchronousMode = true;
            Assert.True(await host.InitializeAsync("ravia-canvas", 640f, 320f, 1f));

            // 1. Live component renders 2 interleaved standalone (600x600) images -> multi-batch @group(1) switching!
            var comp = new MultiBatchStandaloneComponent();
            host.MountRoot(comp);
            Assert.True(backend.LastBatches.Length >= 3, $"Expected >= 3 draw batches switching standalone @group(1), got {backend.LastBatches.Length}");

            // O(1) theme-only replay preserves ALL multi-batch draw runs with 0 relayouts!
            int layoutsBeforeTheme = host.LayoutPassCount;
            host.SetThemePalette(ThemePalettes.Light);
            Assert.True(host.RenderFrame());
            Assert.Equal(layoutsBeforeTheme, host.LayoutPassCount);
            Assert.Equal(1, backend.ThemeOnlyUploadCount);
            Assert.Equal(backend.LastBatches.Length, backend.LastThemeReplayBatchCount);

            // 2. Current-frame LRU pinning: MountRoot submitted frame 1 (advancing activeFrame to 2).
            // Uploading 4 standalone textures on frame 2 evicts frame-1 comp images without evicting frame-2 pinned textures!
            int evictionsBeforeSameFrame = backend.TotalImageEvictions;
            byte[] largePixels = new byte[600 * 600 * 4];
            for (int i = 0; i < 4; i++)
            {
                Assert.True(host.Images.TryStageRawRgba8OnUiThread(largePixels, 600u, 600u, out ImageHandle hSame));
                Assert.True(hSame.IsValid);
            }

            // Active-frame (frame 2) pinned textures are never evicted mid-frame even when exceeding MaxStandaloneImageCount (3).
            Assert.True(backend.StandaloneImageCount >= 4);

            // Earlier-frame subscribed cached standalone images from comp WERE evicted when frame 2 uploaded -> DrainEvictionsOnUiThread marks comp dirty!
            int rendersBeforeEvict = comp.RenderCount;
            int drained = host.ImageCache.DrainEvictionsOnUiThread(host.Components);
            Assert.True(drained > 0, $"Expected > 0 drained evictions, got {drained}");
            Assert.True(host.Components.HasDirtyComponents, "Evicting a subscribed cached standalone <Image> must mark its component dirty.");
            Assert.True(host.RenderFrame());
            Assert.True(comp.RenderCount > rendersBeforeEvict, $"Expected component re-render after eviction dirtying (before={rendersBeforeEvict}, after={comp.RenderCount}).");

            // RenderFrame advanced activeFrame -> uploading 1 standalone texture on the new frame settles resident count back within MaxStandaloneImageCount & VRAM budget.
            Assert.True(host.Images.TryStageRawRgba8OnUiThread(largePixels, 600u, 600u, out ImageHandle hNext));
            Assert.True(hNext.IsValid);
            _ = host.ImageCache.DrainEvictionsOnUiThread(host.Components);

            WebGpuAtlasMetrics metrics = host.GetAtlasMetrics();
            Assert.True(backend.TotalImageEvictions > evictionsBeforeSameFrame + 2,
                $"Expected > {evictionsBeforeSameFrame + 2} total evictions, got {backend.TotalImageEvictions}");
            Assert.InRange(metrics.StandaloneImageCount, 1, 3);
            Assert.True(metrics.StandaloneImageVramBytes <= 5L * 1024L * 1024L);
            Assert.True(metrics.TotalImageEvictions >= 3);
        }

        // 3. Disposal order: _images.Dispose() released GPU image textures strictly BEFORE _backend.Dispose()!
        Assert.True(backend.IsDisposed);
        Assert.True(releaseCallbacks > 0);
        Assert.True(releasedBeforeBackendDispose);
    }

    [Fact]
    public async Task NiceToHave_PercentSizedWarmImage_SettlesOnFrame1_AndWebGpuAtlasShowcase_ZeroGc()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        host.ImageCache.SynchronousMode = true;
        Assert.True(await host.InitializeAsync("ravia-canvas", 960f, 640f, 2f));

        var pctComp = new PercentWarmImageComponent();
        host.MountRoot(pctComp);
        Assert.True(host.Emitter.ImageInstanceCount >= 1);

        using var showcaseBackend = new MockWebGpuBackend();
        using var showcaseHost = new RaviaWebGpuHost(showcaseBackend);
        showcaseHost.ImageCache.SynchronousMode = true;
        Assert.True(await showcaseHost.InitializeAsync("ravia-canvas", 1024f, 720f, 1.5f));

        var showcase = new WebGpuAtlasShowcase();
        showcaseHost.MountRoot(showcase);
        Assert.True(showcaseHost.Emitter.GlyphInstanceCount > 0);
        Assert.True(showcaseHost.Emitter.ImageInstanceCount >= 2);
        Assert.True(showcaseHost.Emitter.GradientCount >= 1);

        for (int i = 0; i < 2; i++)
        {
            showcaseHost.Components.MarkComponentDirty(showcaseHost.Components.RootId);
            Assert.True(showcaseHost.RenderFrame());
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 30; f++)
        {
            showcaseHost.Components.MarkComponentDirty(showcaseHost.Components.RootId);
            Assert.True(showcaseHost.RenderFrame());
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void NiceToHave_TextMetricsProvider_SingleAndMultilineCaretHitTestAndSelection()
    {
        using var backend = new MockWebGpuBackend();
        var cache = new WebGpuGlyphCache(backend);
        var measure = new WebGpuTextMeasure(cache);

        ReadOnlySpan<byte> text = "Hello Ravia WebGPU"u8;
        float x0 = measure.MeasureCaretX(text, 0, fontSize: 16f, lineHeight: 22f, fontWeight: 400, dpiScale: 1f);
        float x5 = measure.MeasureCaretX(text, 5, fontSize: 16f, lineHeight: 22f, fontWeight: 400, dpiScale: 1f);
        float xEnd = measure.MeasureCaretX(text, text.Length, fontSize: 16f, lineHeight: 22f, fontWeight: 400, dpiScale: 1f);

        Assert.Equal(0f, x0, 1e-3f);
        Assert.True(x5 > 0f && xEnd > x5);
        int hit = measure.HitTestX(text, x5, fontSize: 16f, lineHeight: 22f, fontWeight: 400, dpiScale: 1f);
        Assert.InRange(hit, 4, 6);

        // Multiline caret, hit-test, and selection rects across explicit newline.
        ReadOnlySpan<byte> multi = "Line one\nLine two"u8;
        MultilineCaretMetrics cm = measure.MeasureMultilineCaret(multi, multi.Length, 400f, 16f, 20f, 400, 1f);
        Assert.Equal(2u, cm.LineCount);
        Assert.Equal(1u, cm.VisualLineIndex);
        Assert.Equal(20f, cm.Y, 1e-3f);

        int mlHit = measure.HitTestMultiline(multi, 2f, 25f, 400f, 16f, 20f, 400, 1f);
        Assert.True(mlHit >= 9, $"Expected hit on second line (byte >= 9), got {mlHit}");

        Span<SelectionRect> rects = stackalloc SelectionRect[4];
        int rectCount = measure.MeasureMultilineSelectionRects(multi, 2, multi.Length - 2, 400f, 16f, 20f, 400, 1f, rects);
        Assert.Equal(2, rectCount);
        Assert.Equal(0f, rects[0].Y, 1e-3f);
        Assert.Equal(20f, rects[1].Y, 1e-3f);
    }

    /// <summary>
    /// Text must be measured at the width it really gets. Measured wider, it is too short and the next element overlaps it.
    /// </summary>
    [Theory]
    [InlineData("full width with a maximum")]
    [InlineData("automatic width with a maximum")]
    [InlineData("in a limited column")]
    [InlineData("in a grid cell")]
    public void TextWithAWidthLimit_WrapsAtTheLimitedWidth(string layout)
    {
        using var backend = new MockWebGpuBackend();
        var cache = new WebGpuGlyphCache(backend);
        var measure = new WebGpuTextMeasure(cache);
        var solver = new WebGpuFlexLayout();

        (LayoutBox limited, LayoutBox next) = Solve(layout, limit: true);
        (LayoutBox plain, _) = Solve("plain", limit: true);
        Assert.Equal(100f, limited.Width, 0.5f);
        Assert.True(limited.Height > 20f, $"The text did not wrap: {limited.Height}.");
        Assert.Equal(plain.Height, limited.Height, 0.5f);
        Assert.True(next.Y >= limited.Y + limited.Height - 0.5f, $"The next element at {next.Y} overlaps text ending at {limited.Y + limited.Height}.");

        (LayoutBox Text, LayoutBox Next) Solve(string name, bool limit)
        {
            using var arena = new FrameArena();
            FrameBuilder b = arena.BeginFrame(400f, 600f, 1f);
            Style parent = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(200f), AlignItems = AlignItems.FlexStart, FlexShrink = 0f };
            Style text = Style.Default with { FontSize = 14f, LineHeight = 20f, FlexShrink = 0f };
            Dimension half = limit ? Dimension.Percent(50f) : Dimension.Auto;
            b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(400f), AlignItems = AlignItems.FlexStart }, 1u, 1u);
            if (name == "in a grid cell") parent.GridColumns = 1;
            b.OpenCol(in parent, 1u, 2u);
            bool wrapped = name == "in a limited column";
            if (wrapped) b.OpenCol(Style.Default with { Direction = FlexDirection.Column, MaxWidth = half, FlexShrink = 0f }, 1u, 5u);
            text = name switch
            {
                "full width with a maximum" => text with { Width = Dimension.Percent(100f), MaxWidth = half },
                "automatic width with a maximum" => text with { MaxWidth = half, MinWidth = half },
                "in a limited column" => text with { Width = Dimension.Percent(100f) },
                "in a grid cell" => text with { Width = half },
                _ => text with { Width = Dimension.Px(100f) },
            };
            b.Text(in text, "These words need several lines at half of the width"u8, 1u, 3u);
            if (wrapped) b.CloseCol();
            b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(20f), FlexShrink = 0f }, 1u, 4u);
            b.CloseCol();
            b.CloseCol();
            solver.ComputeLayout(arena, cache, measure, images: null, currentFrame: 1u);
            return (FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 3u), FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 4u));
        }
    }

    /// <summary>A square follows its limited width, so it stays a square. Expected sizes are from Chromium.</summary>
    [Theory]
    [InlineData(100f, 110f)]
    [InlineData(20f, 80f)]
    public void SquareWithAPercentageWidth_FollowsTheLimitedWidth(float percent, float maximum)
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(400f, 500f, 1f);
        b.OpenCol(Style.Default with { Direction = FlexDirection.Column, AlignItems = AlignItems.FlexStart, Width = Dimension.Px(400f), Height = Dimension.Px(500f) }, 1u, 1u);
        b.Box(Style.Default with { AspectRatio = AspectRatioPreset.Square, Width = Dimension.Percent(percent), MaxWidth = Dimension.Px(maximum), MinHeight = Dimension.Px(0f) }, 1u, 2u);
        b.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) }, 1u, 3u);
        b.CloseCol();
        new WebGpuFlexLayout().ComputeLayout(arena);

        float size = MathF.Min(400f * percent / 100f, maximum);
        LayoutBox square = FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 2u);
        Assert.Equal(size, square.Width, 0.01f);
        Assert.Equal(size, square.Height, 0.01f);
        Assert.Equal(size, FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 3u).Y, 0.01f);
    }

    /// <summary>
    /// A minimum can be larger than the basis or the share of an item. The next item must start after it.
    /// Expected positions without growing are from Chromium.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void PercentageMinimumAboveTheFlexBasis_DoesNotOverlapTheNextItem(bool row, bool grows)
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(200f, 200f, 1f);
        Style parent = Style.Default with { Direction = row ? FlexDirection.Row : FlexDirection.Column, AlignItems = AlignItems.FlexStart, Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
        _ = row ? b.OpenRow(in parent, 1u, 1u) : b.OpenCol(in parent, 1u, 1u);
        Style first = Style.Default with { FlexBasis = Dimension.Px(grows ? 0f : 40f), FlexGrow = grows ? 1f : 0f, FlexShrink = 0f };
        first = row
            ? first with { MinWidth = Dimension.Percent(50f), Height = Dimension.Px(20f) }
            : first with { MinHeight = Dimension.Percent(50f), Width = Dimension.Px(20f) };
        b.Box(in first, 1u, 2u);
        if (grows) b.Box(Style.Default with { FlexBasis = Dimension.Px(0f), FlexGrow = 2f, Width = row ? Dimension.Auto : Dimension.Px(20f), Height = row ? Dimension.Px(20f) : Dimension.Auto }, 1u, 3u);
        else b.Box(Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(20f), FlexShrink = 0f }, 1u, 3u);
        b.CloseCol();
        new WebGpuFlexLayout().ComputeLayout(arena);

        LayoutBox box = FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 2u);
        LayoutBox next = FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 3u);
        Assert.Equal((100f, 100f), row ? (box.Width, next.X) : (box.Height, next.Y));
    }

    /// <summary>An item that grows shares the space starting from its basis, not from its minimum. Expected widths are from Chromium.</summary>
    [Fact]
    public void GrowingItemWithAMinimum_KeepsItsShare()
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(200f, 100f, 1f);
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), Height = Dimension.Px(100f) }, 1u, 1u);
        b.Box(Style.Default with { FlexBasis = Dimension.Px(0f), FlexGrow = 1f, MinWidth = Dimension.Px(60f) }, 1u, 2u);
        b.Box(Style.Default with { FlexBasis = Dimension.Px(0f), FlexGrow = 1f }, 1u, 3u);
        b.CloseRow();
        new WebGpuFlexLayout().ComputeLayout(arena);

        Assert.Equal(100f, FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 2u).Width);
        Assert.Equal(100f, FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 3u).Width);
    }

    /// <summary>A maximum that is not reached does not change how items shrink. Expected widths are from Chromium.</summary>
    [Fact]
    public void ShrinkingItemsWithAMaximum_ShareTheSpaceEqually()
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(200f, 100f, 1f);
        b.OpenRow(Style.Default with { Direction = FlexDirection.Row, Width = Dimension.Px(200f), Height = Dimension.Px(100f) }, 1u, 1u);
        Style card = Style.Default with { FlexBasis = Dimension.Px(200f), FlexShrink = 1f };
        b.Box(card with { MaxWidth = Dimension.Px(120f) }, 1u, 2u);
        b.Box(in card, 1u, 3u);
        b.CloseRow();
        new WebGpuFlexLayout().ComputeLayout(arena);

        Assert.Equal(100f, FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 2u).Width);
        Assert.Equal(100f, FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 3u).Width);
    }

    /// <summary>An item with a percentage height that is aligned to the center or the end stays inside its grid row.</summary>
    [Theory]
    [InlineData(AlignItems.Center)]
    [InlineData(AlignItems.FlexEnd)]
    public void AlignedItemWithAPercentageHeight_StaysInItsGridRow(AlignItems align)
    {
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(200f, 150f, 1f);
        b.OpenCol(Style.Default with { GridColumns = 2, AlignItems = align, OverflowY = OverflowAxis.Scroll, Width = Dimension.Px(200f), Height = Dimension.Px(150f) }, 1u, 1u);
        b.Box(Style.Default with { Height = Dimension.Percent(100f), MinHeight = Dimension.Px(20f) }, 1u, 2u);
        b.Box(Style.Default with { Height = Dimension.Px(100f) }, 1u, 3u);
        b.Box(Style.Default with { Height = Dimension.Px(30f) }, 1u, 4u);
        b.CloseCol();
        new WebGpuFlexLayout().ComputeLayout(arena);

        LayoutBox item = FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 2u);
        LayoutBox next = FindBoxByKey(arena.ActiveNodes, arena.ActiveLayoutBoxes, 4u);
        Assert.True(item.Y + item.Height <= next.Y, $"The item ends at {item.Y + item.Height}, and the next row starts at {next.Y}.");
    }

    private static LayoutBox FindBoxByKey(ReadOnlySpan<ElementNode> nodes, ReadOnlySpan<LayoutBox> boxes, uint stableKey)
    {
        int count = Math.Min(nodes.Length, boxes.Length);
        for (int i = 0; i < count; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                return boxes[i];
            }
        }

        Assert.Fail($"Node with StableKey={stableKey} not found.");
        return default;
    }
}
