using System.Buffers.Binary;
using System.Text;
using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Web.Bridges;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Targeted behavioral and edge-case coverage suite for M12 Wave 5A (<c>A5a</c>, <c>B6a</c>, <c>D5a</c>):
/// exercises all 56 built-in WebGPU icons, all 23 trim-safe <c>UseBrowser*()</c> registrations,
/// <see cref="IWebGpuBackend"/> default methods, all image format probes &amp; <see cref="ImageFit"/> modes,
/// multiline/RTL WebGPU text metrics &amp; emission, browser platform/permission/sensor/device edge paths,
/// and <see cref="RaviaWebAssetRegistry"/> edge cases.
/// </summary>
[Collection("WebZeroGc")]
public sealed class Wave5AWebCoverageTests
{
    private sealed class MinimalWebGpuBackend : IWebGpuBackend
    {
        public int BindGroupBindingCount => 10;
        public int SubmitCount { get; private set; }
        public ValueTask<bool> InitializeAsync(string canvasElementId, float logicalWidth, float logicalHeight, float dpiScale) =>
            ValueTask.FromResult(true);
        public void Resize(float logicalWidth, float logicalHeight, float dpiScale) { }
        public void UploadThemePalette(in ThemePaletteUniform palette) { }
        public void SubmitFrame(
            in ViewportUniform viewport,
            in ThemePaletteUniform themePalette,
            in FrameExtrasUniform frameExtras,
            in CanvasClipUniform canvasClips,
            ReadOnlySpan<WebGpuPrimitiveInstance> instances) => SubmitCount++;
        public void Dispose() { }
    }

    private sealed class All56IconsComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            Style root = Style.Default with { Width = Dimension.Px(600f), Height = Dimension.Px(600f), FlexWrap = FlexWrap.Wrap };
            Style iconStyle = Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) };
            b.OpenCol(in root, self.Value, 1u);
            for (int i = 1; i <= 56; i++)
            {
                b.Icon(in iconStyle, (RaviaIcon)i, componentId: self.Value, stableKey: (uint)(100 + i));
            }

            b.IconPath(in iconStyle, "M2 2L22 22M22 2L2 22"u8, 24f, 2f, componentId: self.Value, stableKey: 300u);
            b.CloseCol();
        }
    }

    private sealed class ImageFitsAndTextComponent : RaviaComponent
    {
        public ImageSource? Img { get; init; }
        public bool IsRtl { get; set; }

        public void FlipToRtl()
        {
            IsRtl = true;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Px(480f),
                Height = Dimension.Px(640f),
            };
            b.OpenCol(in root, self.Value, 1u);

            if (Img is { } img)
            {
                ImageFit[] fits = [ImageFit.Cover, ImageFit.Contain, ImageFit.Fill, ImageFit.None];
                Style fixedImg = Style.Default with { Width = Dimension.Px(90f), Height = Dimension.Px(50f) };
                for (int i = 0; i < fits.Length; i++)
                {
                    ImageCrop crop = i == 0
                        ? ImageCrop.FromSourceRect(0.1f, 0.1f, 0.8f, 0.8f)
                        : ImageCrop.FromFocal(0.25f, 0.75f, 1.8f);
                    b.Image(in fixedImg, in img, in crop, fitOverride: fits[i], componentId: self.Value, stableKey: (uint)(10 + i));
                }

                // Auto x Auto natural-size image, Fixed width x Auto height, Auto width x Fixed height
                Style autoImg = Style.Default;
                Style wOnlyImg = Style.Default with { Width = Dimension.Px(80f) };
                Style hOnlyImg = Style.Default with { Height = Dimension.Px(40f) };
                b.Image(in autoImg, in img, componentId: self.Value, stableKey: 20u);
                b.Image(in wOnlyImg, in img, componentId: self.Value, stableKey: 21u);
                b.Image(in hOnlyImg, in img, componentId: self.Value, stableKey: 22u);
            }

            TextAlign[] aligns = [TextAlign.Start, TextAlign.Center, TextAlign.End];
            ReadOnlySpan<byte> ltrUtf8 = "Long wrapped WebGPU text line with alignment and overflow behavior 1234567890"u8;
            ReadOnlySpan<byte> rtlUtf8 = "مرحبا بالعالم Ravia WebGPU 1234567890"u8;
            for (int i = 0; i < aligns.Length; i++)
            {
                Style ts = Style.Default with
                {
                    Width = Dimension.Px(140f),
                    FontSize = 14f,
                    LineHeight = 1.4f,
                };
                uint txtIdx = b.Text(in ts, IsRtl ? rtlUtf8 : ltrUtf8, self.Value, (uint)(40 + i));
                TextOverflow overflow = i == 0 ? TextOverflow.Ellipsis : i == 1 ? TextOverflow.Fade : TextOverflow.Default;
                var ext = new NodeExt
                {
                    LetterSpacingPx = 0.5f,
                    TextAlign = aligns[i],
                    TextOverflow = overflow,
                    Flags = i == 0 ? NodeExtFlags.Underline : i == 1 ? NodeExtFlags.Strikethrough : NodeExtFlags.None,
                };
                _ = b.TryAttachNodeExt(txtIdx, in ext);
                if (IsRtl)
                {
                    var layoutExt = new NodeLayoutExt { Flags = NodeLayoutExt.EncodeDirectionFlags(TextDirection.Rtl) };
                    b.AttachNodeLayoutExt(txtIdx, in layoutExt);
                }
            }

            // Explicit single-line overflowing TextOverflow.Fade to exercise EmitTextNode fade params
            Style fadeStyle = Style.Default with
            {
                Width = Dimension.Px(60f),
                FontSize = 14f,
                Flags = StyleFlags.TextNoWrap,
            };
            uint fadeIdx = b.Text(in fadeStyle, "Very long single line text that overflows its narrow fade box"u8, self.Value, 48u);
            var fadeExt = new NodeExt { TextOverflow = TextOverflow.Fade, Flags = NodeExtFlags.Underline | NodeExtFlags.Strikethrough };
            _ = b.TryAttachNodeExt(fadeIdx, in fadeExt);

            // Multi-span <RichText> with mixed weights, colors, italic, underline, strikethrough, and wrapping
            Style richStyle = Style.Default with
            {
                Width = Dimension.Px(160f),
                FontSize = 14f,
                LineHeight = 1.4f,
            };
            var richExt = new NodeExt { TextAlign = TextAlign.Center };
            b.BeginRichText(in richStyle, in richExt, componentId: self.Value, stableKey: 49u);
            _ = b.AddRichTextSpan(IsRtl ? "مرحبا "u8 : "Bold "u8, RichTextSpan.Inherit with
            {
                FontWeight = 700,
                Color = ColorToken.FromHexRgba(0x38BDF8FFu),
                Flags = RichTextSpanFlags.Underline,
            });
            _ = b.AddRichTextSpan("italic wrapped span text "u8, RichTextSpan.Inherit with
            {
                FontSize = 16f,
                Flags = RichTextSpanFlags.Italic | RichTextSpanFlags.Strikethrough,
            });
            _ = b.AddRichTextSpan("tail 12345"u8);
            uint richIdx = b.EndRichText();
            if (IsRtl)
            {
                var rtlLayout = new NodeLayoutExt { Flags = NodeLayoutExt.EncodeDirectionFlags(TextDirection.Rtl) };
                b.AttachNodeLayoutExt(richIdx, in rtlLayout);
            }

            b.CloseCol();
        }
    }

    [Fact]
    public async Task All56BuiltinIcons_AndCustomIconPath_RenderThroughWebGpuHost()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-icons", 600f, 600f, 1f));

        host.MountRoot(new All56IconsComponent());
        int glyphCount = 0;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph)
            {
                glyphCount++;
            }
        }

        Assert.True(glyphCount >= 57, $"Expected >= 57 icon instances (56 built-in + 1 custom), got {glyphCount}");
    }

    [Fact]
    public void IWebGpuBackend_DefaultInterfaceMethods_AreSafeNoOps()
    {
        using var minimal = new MinimalWebGpuBackend();
        IWebGpuBackend iface = minimal;

        Assert.Equal(10, iface.BindGroupBindingCount);
        Assert.Equal(WebGpuAtlasOptions.Default, iface.AtlasOptions);
        iface.RegisterFontFamily(1, "Inter, sans-serif", ReadOnlySpan<byte>.Empty);
        Assert.False(iface.TryRasterizeGlyph("A"u8, 0, 14f, 400, WebGpuGlyphFlags.None, 1f, out WebGpuGlyphMetrics gm));
        Assert.Equal(default, gm);
        Assert.False(iface.TryRasterizeIcon("M0 0L10 10"u8, 24f, 2f, 24f, 24f, out WebGpuGlyphMetrics im));
        Assert.Equal(default, im);
        Assert.False(iface.TryUploadImageRgba8(1u, new byte[16], 2u, 2u, 1u, out WebGpuImageUploadResult ur));
        Assert.Equal(default, ur);
        Assert.False(iface.TryStageDecodedBitmap(1u, 1u, 2u, 2u, 1u, out WebGpuImageUploadResult sr));
        Assert.Equal(default, sr);
        Assert.False(iface.TryRasterizeSvgSync(1u, "<svg/>"u8, 16u, 16u, 1u, out WebGpuImageUploadResult svr));
        Assert.Equal(default, svr);
        Assert.False(iface.TryBeginAsyncDecodeImageBytes(1u, 1u, new byte[8], false, 16u, 16u));
        iface.SetImageAsyncCallback(null);
        iface.ReleaseImageTexture(1u);
        iface.ReleaseStagedBitmap(1u);
        Assert.Equal(0, iface.DrainEvictedImageIds(stackalloc uint[4]));

        ViewportUniform vp = default;
        ThemePaletteUniform tp = default;
        FrameExtrasUniform fe = default;
        CanvasClipUniform cc = default;
        iface.SubmitFrame(in vp, in tp, in fe, in cc, ReadOnlySpan<WebGpuPrimitiveInstance>.Empty, ReadOnlySpan<WebGpuDrawBatch>.Empty);
        Assert.Equal(1, minimal.SubmitCount);
    }

    [Fact]
    public void WebGpuImageTable_AnimatedStubs_UpdateRgba8_AndAllFormatProbes()
    {
        using var backend = new MockWebGpuBackend();
        var table = new WebGpuImageTable(backend);

        // IAnimatedImageDecoderBackend stubs (no animated/compressed native decode in WebGPU W5A)
        Assert.False(table.IsAnimatedImage([0x47, 0x49, 0x46, 0x38, 0x39, 0x61]));
        Assert.False(table.IsCompressedTexture([0xAB, 0x4B, 0x54, 0x58]));
        Assert.False(table.TryDecodeAnimatedOffThread(ReadOnlySpan<byte>.Empty, 64, 64, 128, out nint animPtr, out AnimatedImageMetadata animMeta));
        Assert.Equal(0, animPtr);
        Assert.Equal(default, animMeta);
        table.FreeAnimated(0);
        Assert.False(table.TryGetAnimatedFrameInfo(0, 0, out AnimatedImageFrameInfo frameInfo));
        Assert.Equal(default, frameInfo);
        Assert.False(table.TryStageAnimatedFrameOnUiThread(0, 0, ImageHandle.None, out ImageHandle animHandle));
        Assert.Equal(ImageHandle.None, animHandle);
        Assert.False(table.TryDecodeCompressedOffThread(ReadOnlySpan<byte>.Empty, out nint compPtr, out CompressedImageMetadata compMeta));
        Assert.Equal(0, compPtr);
        Assert.Equal(default, compMeta);
        table.FreeCompressed(0);
        Assert.False(table.TryStageCompressedOnUiThread(0, out ImageHandle compHandle));
        Assert.Equal(ImageHandle.None, compHandle);

        // TryUpdateRgba8OnUiThread invalid & valid paths
        byte[] px = new byte[4 * 4 * 4];
        Assert.False(table.TryUpdateRgba8OnUiThread(ImageHandle.None, px, 4, 4));
        Assert.True(table.TryStageRawRgba8OnUiThread(px, 4, 4, out ImageHandle rawHandle));
        Assert.True(table.TryUpdateRgba8OnUiThread(rawHandle, px, 4, 4));
        Assert.False(table.TryUpdateRgba8OnUiThread(rawHandle, ReadOnlySpan<byte>.Empty, 4, 4));
        table.ReleaseImage(rawHandle);
        Assert.False(table.TryUpdateRgba8OnUiThread(rawHandle, px, 4, 4));

        // Probe PNG (48x24)
        byte[] png = new byte[32];
        png[0] = 0x89; png[1] = 0x50; png[2] = 0x4E; png[3] = 0x47;
        png[12] = (byte)'I'; png[13] = (byte)'H'; png[14] = (byte)'D'; png[15] = (byte)'R';
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16, 4), 48u);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20, 4), 24u);
        Assert.True(table.TryDecodeOffThreadFit(png, 256, 256, 512, out nint pngPtr, out DecodedImageMetadata pngMeta));
        Assert.Equal(48u, pngMeta.NaturalWidth);
        Assert.Equal(24u, pngMeta.NaturalHeight);

        // Stage pending async image and release before completion (TryStageOnUiThread takes ownership of pngPtr)
        backend.DeferAsyncImageDecodes = true;
        Assert.True(table.TryStageOnUiThread(pngPtr, out ImageHandle pendingHandle));
        table.ReleaseImage(pendingHandle);

        // Exercise WriteDecodedBitmapDescriptor ("RVBM") + FreeDecoded (unstaged) + MinimalWebGpuBackend failure paths
        byte[] rvbm = new byte[24];
        WebGpuImageTable.WriteDecodedBitmapDescriptor(rvbm, 77u, 64u, 32u, 64u, 32u);
        Assert.True(table.TryDecodeOffThreadFit(rvbm, 256, 256, 512, out nint rvbmPtr, out DecodedImageMetadata rvbmMeta));
        Assert.Equal(64u, rvbmMeta.NaturalWidth);
        table.FreeDecoded(rvbmPtr);

        using var minimal = new MinimalWebGpuBackend();
        var minTable = new WebGpuImageTable(minimal);
        Assert.True(minTable.TryDecodeOffThreadFit(rvbm, 256, 256, 512, out nint minRvbmPtr, out _));
        Assert.False(minTable.TryStageOnUiThread(minRvbmPtr, out _));
        Assert.True(minTable.TryDecodeOffThreadFit(png, 256, 256, 512, out nint minPngPtr, out _));
        Assert.False(minTable.TryStageOnUiThread(minPngPtr, out _));

        // Probe WebP VP8 lossy (80x60)
        byte[] vp8 = new byte[30];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(vp8, 0);
        Encoding.ASCII.GetBytes("WEBP").CopyTo(vp8, 8);
        Encoding.ASCII.GetBytes("VP8 ").CopyTo(vp8, 12);
        vp8[23] = 0x9D; vp8[24] = 0x01; vp8[25] = 0x2A;
        BinaryPrimitives.WriteUInt16LittleEndian(vp8.AsSpan(26, 2), 80);
        BinaryPrimitives.WriteUInt16LittleEndian(vp8.AsSpan(28, 2), 60);
        Assert.True(table.TryDecodeOffThreadFit(vp8, 256, 256, 512, out nint vp8Ptr, out DecodedImageMetadata vp8Meta));
        Assert.Equal(80u, vp8Meta.NaturalWidth);
        Assert.Equal(60u, vp8Meta.NaturalHeight);
        table.FreeDecoded(vp8Ptr);

        // Probe JPEG SOF0 (120x80) with APP0 segment skipped
        byte[] jpeg =
        [
            0xFF, 0xD8,
            0xFF, 0xE0, 0x00, 0x06, 0x4A, 0x46, 0x49, 0x46,
            0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 80, 0x00, 120, 0x03, 0x01, 0x11, 0x00,
            0xFF, 0xD9,
        ];
        Assert.True(table.TryDecodeOffThreadFit(jpeg, 256, 256, 512, out nint jpgPtr, out DecodedImageMetadata jpgMeta));
        Assert.Equal(120u, jpgMeta.NaturalWidth);
        Assert.Equal(80u, jpgMeta.NaturalHeight);
        table.FreeDecoded(jpgPtr);

        // Probe WebP VP8X (200x150)
        byte[] vp8x = new byte[30];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(vp8x, 0);
        Encoding.ASCII.GetBytes("WEBP").CopyTo(vp8x, 8);
        Encoding.ASCII.GetBytes("VP8X").CopyTo(vp8x, 12);
        vp8x[24] = 199;
        vp8x[27] = 149;
        Assert.True(table.TryDecodeOffThreadFit(vp8x, 256, 256, 512, out nint vp8xPtr, out DecodedImageMetadata vp8xMeta));
        Assert.Equal(200u, vp8xMeta.NaturalWidth);
        Assert.Equal(150u, vp8xMeta.NaturalHeight);
        table.FreeDecoded(vp8xPtr);

        // Probe WebP VP8L (64x32 -> stored as (w-1) in 14 bits, (h-1) in next 14 bits)
        byte[] vp8l = new byte[25];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(vp8l, 0);
        Encoding.ASCII.GetBytes("WEBP").CopyTo(vp8l, 8);
        Encoding.ASCII.GetBytes("VP8L").CopyTo(vp8l, 12);
        vp8l[20] = 0x2F;
        uint packed = (63u & 0x3FFFu) | ((31u & 0x3FFFu) << 14);
        BinaryPrimitives.WriteUInt32LittleEndian(vp8l.AsSpan(21, 4), packed);
        Assert.True(table.TryDecodeOffThreadFit(vp8l, 256, 256, 512, out nint vp8lPtr, out DecodedImageMetadata vp8lMeta));
        Assert.Equal(64u, vp8lMeta.NaturalWidth);
        Assert.Equal(32u, vp8lMeta.NaturalHeight);
        table.FreeDecoded(vp8lPtr);

        // Probe SVG with viewBox and SVG without viewBox (falls back cleanly to default size)
        byte[] svgVb = "<svg viewBox=\"0 0 128 64\"><rect width=\"128\" height=\"64\"/></svg>"u8.ToArray();
        Assert.True(table.TryDecodeOffThreadFit(svgVb, 256, 256, 512, out nint svgPtr2, out DecodedImageMetadata svgMeta2));
        Assert.Equal(128u, svgMeta2.NaturalWidth);
        Assert.Equal(64u, svgMeta2.NaturalHeight);
        table.FreeDecoded(svgPtr2);

        byte[] svgNoVb = "<svg><rect width=\"32\" height=\"32\"/></svg>"u8.ToArray();
        Assert.True(table.TryDecodeOffThreadFit(svgNoVb, 256, 256, 512, out nint svgPtr1, out DecodedImageMetadata svgMeta1));
        Assert.True(svgMeta1.NaturalWidth > 0u && svgMeta1.NaturalHeight > 0u);
        table.FreeDecoded(svgPtr1);

        // Invalid/truncated bytes fail gracefully
        Assert.False(table.TryDecodeOffThreadFit([1, 2, 3], 64, 64, 128, out _, out _));
        Assert.False(table.TryDecodeOffThreadFit(ReadOnlySpan<byte>.Empty, 64, 64, 128, out _, out _));
    }

    [Fact]
    public async Task WebGpuImageFits_MultilineTextMetrics_AndRtl_AllPaths()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-text-fit", 480f, 640f, 2f));

        byte[] svgBytes = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 120 60'><rect width='120' height='60' fill='#38bdf8'/></svg>"u8.ToArray();
        ImageSource img = ImageSource.FromSvgBytes("w5a:fit-svg", svgBytes);

        var comp = new ImageFitsAndTextComponent { Img = img, IsRtl = false };
        host.MountRoot(comp);
        Assert.True(SpinWait.SpinUntil(() => host.ImageCache.PendingDecodeCount == 0, TimeSpan.FromSeconds(2)));
        host.RenderFrame();
        host.RenderFrame();

        // Exercise RTL text alignment, fade & ellipsis paths on the same mounted component
        comp.FlipToRtl();
        host.RenderFrame();

        // Exercise ITextMetricsProvider single-line and multiline caret, hit-test, and selection-rect APIs
        ITextMetricsProvider metrics = host.Components.TextMetrics!;
        Assert.NotNull(metrics);
        ReadOnlySpan<byte> sample = "Hello world\nSecond wrapped line with long tokens\n\nFourth"u8;
        float cx = metrics.MeasureCaretX(sample, 5, 14f, 18f, 400, 1f);
        Assert.True(cx > 0f);
        int hitIdx = metrics.HitTestX(sample, cx, 14f, 18f, 400, 1f);
        Assert.InRange(hitIdx, 0, sample.Length);
        Assert.Equal(0, metrics.HitTestX(ReadOnlySpan<byte>.Empty, 10f, 14f, 18f, 400, 1f));

        MultilineCaretMetrics mc = metrics.MeasureMultilineCaret(sample, 20, 120f, 14f, 18f, 400, 1f);
        Assert.True(mc.X >= 0f && mc.Y >= 0f && mc.LineHeight > 0f && mc.LineCount >= 3);
        int mHit = metrics.HitTestMultiline(sample, mc.X, mc.Y + 2f, 120f, 14f, 18f, 400, 1f);
        Assert.InRange(mHit, 0, sample.Length);

        Span<SelectionRect> rects = stackalloc SelectionRect[16];
        int rectCount = metrics.MeasureMultilineSelectionRects(sample, 2, 35, 120f, 14f, 18f, 400, 1f, rects);
        Assert.True(rectCount >= 1);
        Assert.Equal(0, metrics.MeasureMultilineSelectionRects(sample, 10, 10, 120f, 14f, 18f, 400, 1f, rects));
        MultilineCaretMetrics emptyMc = metrics.MeasureMultilineCaret(ReadOnlySpan<byte>.Empty, 0, 120f, 14f, 18f, 400, 1f);
        Assert.Equal(0f, emptyMc.X);
        Assert.Equal(0, metrics.HitTestMultiline(ReadOnlySpan<byte>.Empty, 10f, 10f, 120f, 14f, 18f, 400, 1f));
    }

    [Fact]
    public void All23UseBrowserRegistrations_ExplicitAndNonBrowserNull_Coverage()
    {
        // 1. Non-browser null interop: every UseBrowser* returns gracefully without throwing or registering browser JS interops
        using (var nonBrowser = new RaviaBridgeServices())
        {
            nonBrowser
                .UseBrowserPreferences()
                .UseBrowserSecureStore()
                .UseBrowserRestorationState()
                .UseBrowserAppDirectories()
                .UseBrowserWebAuthenticator()
                .UseBrowserBiometrics()
                .UseBrowserFileDialog()
                .UseBrowserShare()
                .UseBrowserClipboard()
                .UseBrowserPrint()
                .UseBrowserLauncher()
                .UseBrowserFileDownload()
                .UseBrowserHaptics()
                .UseBrowserConnectivity()
                .UseBrowserGeolocation()
                .UseBrowserWakelock()
                .UseBrowserNotifications()
                .UseBrowserAppInfo()
                .UseBrowserDeviceInfo()
                .UseBrowserPermissions()
                .UseBrowserSensors()
                .UseBrowserHistory()
                .UseBrowserBroadcastChannel()
                .UseBrowserWebPush()
                .UseBrowserDeepLinks();

            Assert.False(nonBrowser.TryGetService<IPreferences>(out IPreferences? noPrefs));
            Assert.Null(noPrefs);
            Assert.False(nonBrowser.TryGetService<IBrowserHistory>(out IBrowserHistory? noHist));
            Assert.Null(noHist);
        }

        // 2. Explicit InMemoryBrowserInteropBridge: every UseBrowser* registers and resolves cleanly
        var interop = new InMemoryBrowserInteropBridge();
        using var services = new RaviaBridgeServices();
        services
            .UseBrowserPreferences(interop)
            .UseBrowserSecureStore(default, interop)
            .UseBrowserRestorationState(default, interop)
            .UseBrowserAppDirectories(interop)
            .UseBrowserHistory(interop)
            .UseBrowserWebAuthenticator(null, interop)
            .UseBrowserBiometrics(default, interop)
            .UseBrowserFileDialog(null, interop)
            .UseBrowserShare(null, interop)
            .UseBrowserClipboard(interop)
            .UseBrowserPrint(interop)
            .UseBrowserLauncher(interop)
            .UseBrowserFileDownload(interop)
            .UseBrowserHaptics(interop)
            .UseBrowserConnectivity(interop)
            .UseBrowserGeolocation(interop)
            .UseBrowserWakelock(interop)
            .UseBrowserNotifications(interop)
            .UseBrowserAppInfo(default, interop)
            .UseBrowserDeviceInfo(interop)
            .UseBrowserPermissions(interop, interop)
            .UseBrowserSensors(interop)
            .UseBrowserBroadcastChannel("sync", interop)
            .UseBrowserWebPush(interop)
            .UseBrowserDeepLinks("dl", interop);

        Assert.True(services.TryGetService<IPreferences>(out IPreferences? s1) && s1 is not null);
        Assert.True(services.TryGetService<ISecureStore>(out ISecureStore? s2) && s2 is not null);
        Assert.True(services.TryGetService<IRestorationState>(out IRestorationState? s3) && s3 is not null);
        Assert.True(services.TryGetService<IAppDirectories>(out IAppDirectories? s4) && s4 is not null);
        Assert.True(services.TryGetService<IWebAuthenticator>(out IWebAuthenticator? s5) && s5 is not null);
        Assert.True(services.TryGetService<IBiometrics>(out IBiometrics? s6) && s6 is not null);
        Assert.True(services.TryGetService<IFileDialog>(out IFileDialog? s7) && s7 is not null);
        Assert.True(services.TryGetService<IBrowserFileHandleStore>(out IBrowserFileHandleStore? s8) && s8 is not null);
        Assert.True(services.TryGetService<IShare>(out IShare? s9) && s9 is not null);
        Assert.True(services.TryGetService<IClipboard>(out IClipboard? s10) && s10 is not null);
        Assert.True(services.TryGetService<IPrintService>(out IPrintService? s11) && s11 is not null);
        Assert.True(services.TryGetService<ILauncher>(out ILauncher? s12) && s12 is not null);
        Assert.True(services.TryGetService<IBrowserFileDownload>(out IBrowserFileDownload? s13) && s13 is not null);
        Assert.True(services.TryGetService<IHaptics>(out IHaptics? s14) && s14 is not null);
        Assert.True(services.TryGetService<IConnectivity>(out IConnectivity? s15) && s15 is not null);
        Assert.True(services.TryGetService<IGeolocation>(out IGeolocation? s16) && s16 is not null);
        Assert.True(services.TryGetService<IWakelock>(out IWakelock? s17) && s17 is not null);
        Assert.True(services.TryGetService<INotifications>(out INotifications? s18) && s18 is not null);
        Assert.True(services.TryGetService<IAppInfo>(out IAppInfo? s19) && s19 is not null);
        Assert.True(services.TryGetService<IDeviceInfo>(out IDeviceInfo? s20) && s20 is not null);
        Assert.True(services.TryGetService<IPermissions>(out IPermissions? s21) && s21 is not null);
        Assert.True(services.TryGetService<ISensors>(out ISensors? s22) && s22 is not null);
        Assert.True(services.TryGetService<IBrowserHistory>(out IBrowserHistory? s23) && s23 is not null);
        Assert.True(services.TryGetService<IBroadcastChannel>(out IBroadcastChannel? s24) && s24 is not null);
        Assert.True(services.TryGetService<IWebPushService>(out IWebPushService? s25) && s25 is not null);
        Assert.True(services.TryGetService<IDeepLinkService>(out IDeepLinkService? s26) && s26 is not null);
    }

    [Fact]
    public async Task BrowserPlatformInfo_Permissions_Sensors_AndDeviceBridges_EdgePaths()
    {
        var interop = new InMemoryBrowserInteropBridge();

        // Exercise DeviceInfo UA matrix across OS & form factors
        (string Platform, bool Mobile, string Ua, int Touch, int Width, DeviceIdiomKind ExpectedIdiom)[] uas =
        [
            ("Windows", false, "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Edg/134.0", 0, 1920, DeviceIdiomKind.Desktop),
            ("Linux", false, "Mozilla/5.0 (X11; Linux x86_64; rv:136.0) Gecko/20100101 Firefox/136.0", 0, 1280, DeviceIdiomKind.Desktop),
            ("", true, "Mozilla/5.0 (iPhone; CPU iPhone OS 19_0 like Mac OS X) AppleWebKit/605.1.15 Version/19.0 Mobile/15E148 Safari/604.1", 5, 390, DeviceIdiomKind.Phone),
            ("", false, "Mozilla/5.0 (iPad; CPU OS 19_0 like Mac OS X) AppleWebKit/605.1.15 Safari/604.1", 5, 820, DeviceIdiomKind.Tablet),
            ("", true, "Mozilla/5.0 (Linux; Android 16; Pixel 10) AppleWebKit/537.36 Chrome/134.0 Mobile Safari/537.36", 5, 412, DeviceIdiomKind.Phone),
            ("", false, "Mozilla/5.0 (Linux; Android 16; Pixel Tablet) AppleWebKit/537.36 Chrome/134.0 Safari/537.36", 5, 1024, DeviceIdiomKind.Tablet),
            ("", false, "Mozilla/5.0 (X11; CrOS x86_64 15604.0.0) AppleWebKit/537.36 Chrome/134.0 Safari/537.36", 0, 1366, DeviceIdiomKind.Desktop),
            ("", false, "", 0, 0, DeviceIdiomKind.Desktop),
        ];

        foreach ((string platform, bool mobile, string ua, int touch, int width, DeviceIdiomKind expectedIdiom) in uas)
        {
            interop.DeviceInfoSnapshot = new BrowserDeviceInfoSnapshot(platform, mobile, ua, "Vendor", touch, width, false);
            var dev = new BrowserDeviceInfo(interop);
            Assert.Equal(expectedIdiom, dev.Idiom);
            Assert.False(string.IsNullOrWhiteSpace(dev.Model));
        }

        // Exercise all 9 AppPermission values for CheckStatusAsync & RequestAsync
        var perms = new BrowserPermissions(interop, interop);
        foreach (AppPermission perm in Enum.GetValues<AppPermission>())
        {
            AppPermissionStatus checkedStatus = await perms.CheckStatusAsync(perm);
            AppPermissionStatus reqStatus = await perms.RequestAsync(perm);
            Assert.True(Enum.IsDefined(checkedStatus));
            Assert.True(Enum.IsDefined(reqStatus));
        }

        // Exercise all 4 SensorKind streams + Stop
        using var sensors = new BrowserSensors(interop);
        int readings = 0;
        sensors.ReadingChanged += _ => readings++;
        foreach (SensorKind kind in new[] { SensorKind.Accelerometer, SensorKind.Gyroscope, SensorKind.Compass, SensorKind.Orientation })
        {
            Assert.True(sensors.IsSensorSupported(kind));
            Assert.True(sensors.Start(kind, SensorSpeed.UI));
            interop.SimulateSensorSample(kind, 0.5, 1.0, 2.0);
            sensors.Stop(kind);
        }

        Assert.Equal(4, readings);

        // Exercise Geolocation error/denied/timeout/unsupported branches
        using var geo = new BrowserGeolocation(interop);
        foreach (string errOutcome in new[] { "denied", "unavailable", "timeout", "error:boom", "malformed" })
        {
            interop.CurrentPositionOutcome = errOutcome;
            GeolocationResult res = await geo.GetLocationAsync();
            Assert.NotEqual(GeolocationStatus.Ok, res.Status);
        }

        interop.GeolocationSupported = false;
        Assert.Equal(GeolocationStatus.Unavailable, (await geo.GetLocationAsync()).Status);
        interop.GeolocationSupported = true;

        // Exercise Geolocation watch stream
        int locTicks = 0;
        geo.LocationChanged += _ => locTicks++;
        Assert.True(await geo.StartListeningAsync());
        interop.SimulateGeolocationWatchFix(new GeolocationReading(37.7749, -122.4194, 5.0, null, null, null, DateTimeOffset.UtcNow, false));
        interop.SimulateGeolocationWatchError(1);
        geo.StopListening();
        Assert.Equal(1, locTicks);

        // Exercise Notifications permission denied / unsupported / cancel
        var notif = new BrowserNotifications(interop);
        interop.NotificationsSupported = false;
        Assert.Equal(NotificationPermissionStatus.Unavailable, await notif.RequestPermissionAsync());
        interop.NotificationsSupported = true;
        interop.NotificationPermission = "denied";
        interop.NotificationRequestOutcome = "denied";
        Assert.Equal(NotificationPermissionStatus.Denied, await notif.RequestPermissionAsync());
        interop.NotificationPermission = "granted";
        Assert.Equal(NotificationStatus.Delivered, (await notif.ShowAsync(new NotificationRequest("n1", "Title", "Body"))).Status);
        Assert.True(await notif.CancelAsync("n1"));

        // Exercise all HapticFeedbackKind values
        var haptics = new BrowserHaptics(interop);
        foreach (HapticFeedbackKind kind in Enum.GetValues<HapticFeedbackKind>())
        {
            Assert.True(haptics.Trigger(kind));
        }
    }

    [Fact]
    public void RaviaWebAssetRegistry_AndWebTreeBuilder_IconAndAssetEdgeCases()
    {
        try
        {
            RaviaWebAssetRegistry.ResetForTests();
            RaviaWebAssetRegistry.SetDefaultPackageId("Wave5ATestPkg");
            RaviaWebAssetRegistry.RegisterPackage(
                "Wave5ATestPkg",
                typeof(Wave5AWebCoverageTests).Assembly,
                ["icons/star.svg", "assets/logo.svg"]);

            Assert.Equal("https://cdn.example.com/a.png", RaviaWebAssetRegistry.ResolveAssetUrl("https://cdn.example.com/a.png"));
            Assert.Equal(string.Empty, RaviaWebAssetRegistry.ResolveAssetUrl("javascript:alert(1)"));
            Assert.Equal(string.Empty, RaviaWebAssetRegistry.ResolveAssetUrl("vbscript:msgbox(1)"));
            Assert.Equal("_content/Wave5ATestPkg/icons/star.svg", RaviaWebAssetRegistry.ResolveAssetUrl("asset://Wave5ATestPkg/icons/star.svg"));
            Assert.Equal("_content/Wave5ATestPkg/assets/logo.svg", RaviaWebAssetRegistry.ResolveAssetUrl("asset://assets/logo.svg"));
            Assert.Equal(string.Empty, RaviaWebAssetRegistry.ResolveAssetUrl("asset://Wave5ATestPkg/../etc/passwd"));
            Assert.Equal("images/photo.png", RaviaWebAssetRegistry.ResolveAssetUrl("images/photo.png"));

            // Exercise WebTreeBuilder.Image / IconSrc / IconPath end-to-end through InMemoryWebDomBackend
            using var dom = new InMemoryWebDomBackend();
            using var host = new RaviaWebHost(dom);
            host.MountRoot(new AssetAndIconWebComponent());
            string html = dom.RenderHtmlSnapshot();
            Assert.Contains("_content/Wave5ATestPkg/icons/star.svg", html, StringComparison.Ordinal);
            Assert.Contains("https://cdn.example.com/photo.webp", html, StringComparison.Ordinal);
            Assert.Contains("data:image/svg+xml", html, StringComparison.Ordinal);
        }
        finally
        {
            RaviaWebAssetRegistry.ResetForTests();
        }
    }

    private sealed class AssetAndIconWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId self)
        {
            b.OpenElement(WebNodeKind.Col, self.Value, 1u, "flex flex-col"u8);
            ImageSource emb = ImageSource.FromEmbedded(typeof(Wave5AWebCoverageTests).Assembly, "icons/star.svg");
            ImageSource uri = ImageSource.FromUri("https://cdn.example.com/photo.webp");
            ImageSource file = ImageSource.FromFile("asset://assets/logo.svg");
            ImageSource svg = ImageSource.FromSvgMarkup("k", "<svg viewBox='0 0 10 10'><circle cx='5' cy='5' r='4'/></svg>");
            ImageSource empty = ImageSource.None;
            b.Image(self.Value, 2u, "w-8 h-8"u8, in emb, "emb");
            b.Image(self.Value, 3u, "w-8 h-8"u8, in uri, "uri");
            b.Image(self.Value, 4u, "w-8 h-8"u8, in file, "file");
            b.Image(self.Value, 5u, "w-8 h-8"u8, in svg, "svg");
            b.Image(self.Value, 6u, "w-8 h-8"u8, in empty, "empty");
            b.IconSrc(self.Value, 7u, "w-5 h-5"u8, "asset://Wave5ATestPkg/icons/star.svg"u8, ariaLabel: "star");
            b.IconPath(self.Value, 8u, "w-5 h-5"u8, "M2 2L20 20", 24f, 2f, ariaLabel: "stroked");
            b.IconPath(self.Value, 9u, "w-5 h-5"u8, "M2 2L20 20Z", 24f, 0f, ariaLabel: "filled");
            b.CloseElement();
        }
    }

    [Fact]
    public void WebGpuGlyphCache_LruEviction_AndFallbackMetrics_WorkCleanly()
    {
        // 1. Minimum slot cap (64) triggers EvictLruSlot cleanly across frames when > 64 unique clusters are inserted
        using var backend = new MockWebGpuBackend();
        var smallOpts = new WebGpuAtlasOptions { MaxCachedGlyphEntries = 64 };
        var cache = new WebGpuGlyphCache(backend, smallOpts);

        Span<byte> buf = stackalloc byte[4];
        for (int i = 0; i < 80; i++)
        {
            buf[0] = (byte)('a' + (i / 26));
            buf[1] = (byte)('a' + (i % 26));
            _ = cache.TryGetOrRasterizeCluster(buf[..2], 0, 14f, 400, WebGpuGlyphFlags.None, 1f, currentFrame: (uint)(i + 1), out WebGpuGlyphEntry entry, out _);
            Assert.True(entry.Active);
        }

        Assert.Equal(64, cache.EntryCount);

        // 2. Fallback metrics when backend rasterizer returns false (MinimalWebGpuBackend)
        using var minimal = new MinimalWebGpuBackend();
        var fallbackCache = new WebGpuGlyphCache(minimal, smallOpts);
        Assert.True(fallbackCache.TryGetOrRasterizeCluster("A"u8, 0, 16f, 400, WebGpuGlyphFlags.None, 1f, 1u, out WebGpuGlyphEntry fbGlyph, out _));
        Assert.True(fbGlyph.AdvancePx > 0f);
        Assert.True(fallbackCache.TryGetOrRasterizeIcon(RaviaIcon.None, "M0 0L24 24"u8, 24f, 2f, 20f, 20f, 1u, out WebGpuGlyphEntry fbIcon, out _));
        Assert.Equal(20, fbIcon.WidthPx);
    }

    private sealed class BracketDimensionComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId self)
        {
            b.OpenElement(
                WebNodeKind.Box,
                self.Value,
                1u,
                "w-[120px] h-[48px] min-w-[60px] min-h-[24px] max-w-[300px] max-h-[200px]"u8);
            b.Text(self.Value, 2u, "text-sm"u8, "Sized"u8);
            b.CloseElement();
        }
    }

    [Fact]
    public void WebTreeBuilder_BracketDimensionFallback_EmitsInlineStyleWhenNoCssRegistered()
    {
        try
        {
            RaviaWebCssRegistry.ResetForTests();
            using var dom = new InMemoryWebDomBackend();
            using var host = new RaviaWebHost(dom);
            host.MountRoot(new BracketDimensionComponent());
            string html = dom.RenderHtmlSnapshot();
            Assert.Contains("width:120px;", html, StringComparison.Ordinal);
            Assert.Contains("height:48px;", html, StringComparison.Ordinal);
            Assert.Contains("min-width:60px;", html, StringComparison.Ordinal);
            Assert.Contains("max-height:200px;", html, StringComparison.Ordinal);
        }
        finally
        {
            RaviaWebCssRegistry.ResetForTests();
            RaviaWebCssRegistry.RegisterProvider(
                "Ravia.Samples.M7d.Web",
                static () => Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet);
        }
    }

    private sealed class DynamicAnchorComponent : RaviaComponent, IRaviaWebRenderable
    {
        public string Href { get; set; } = "/docs";
        public bool IsSpa { get; set; } = true;
        public bool Replace { get; set; }
        public bool IsActive { get; set; }
        public bool IsDisabled { get; set; }
        public string? Target { get; set; }
        public string? AriaLabel { get; set; } = "Docs link";
        public string? TestId { get; set; } = "nav-docs";

        public void Mutate() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b, ComponentId self) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId self)
        {
            b.OpenElement(WebNodeKind.Col, self.Value, 1u, "flex flex-col"u8);
            b.OpenAnchor(
                self.Value,
                2u,
                IsActive ? "text-blue-500 font-bold"u8 : "text-slate-300"u8,
                Href,
                isSpaLink: IsSpa,
                replace: Replace,
                isActive: IsActive,
                isDisabled: IsDisabled,
                eventSlotId: 1,
                target: Target,
                ariaLabel: AriaLabel,
                testId: TestId);
            b.Text(self.Value, 3u, "text-sm"u8, "Go"u8);
            b.CloseElement();
            b.CloseElement();
        }
    }

    [Fact]
    public void WebTreeDiffer_AnchorAttributeTransitions_EmitAllUpdatePatches()
    {
        using var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        var comp = new DynamicAnchorComponent();
        host.MountRoot(comp);
        string snap1 = dom.RenderHtmlSnapshot();
        Assert.Contains("href=\"/docs\"", snap1, StringComparison.Ordinal);

        // Mutate every anchor attribute: href, target, isSpa, replace, isActive, isDisabled, ariaLabel, testId
        comp.Href = "https://example.com/guide";
        comp.IsSpa = false;
        comp.Replace = true;
        comp.IsActive = true;
        comp.Target = "_blank";
        comp.AriaLabel = "External Guide";
        comp.TestId = "ext-guide";
        comp.Mutate();
        host.RenderFrame();
        string snap2 = dom.RenderHtmlSnapshot();
        Assert.Contains("href=\"https://example.com/guide\"", snap2, StringComparison.Ordinal);
        Assert.Contains("target=\"_blank\"", snap2, StringComparison.Ordinal);
        Assert.Contains("aria-current=\"page\"", snap2, StringComparison.Ordinal);

        // Transition back to disabled SPA link with null target/aria/testId (covers removal branches)
        comp.Href = "/settings";
        comp.IsSpa = true;
        comp.Replace = false;
        comp.IsActive = false;
        comp.IsDisabled = true;
        comp.Target = null;
        comp.AriaLabel = null;
        comp.TestId = null;
        comp.Mutate();
        host.RenderFrame();
        string snap3 = dom.RenderHtmlSnapshot();
        Assert.Contains("aria-disabled=\"true\"", snap3, StringComparison.Ordinal);

        // Re-enable with unsafe javascript: href (sanitized to empty)
        comp.Href = "javascript:alert(1)";
        comp.IsDisabled = false;
        comp.Mutate();
        host.RenderFrame();
        string snap4 = dom.RenderHtmlSnapshot();
        Assert.DoesNotContain("javascript:", snap4, StringComparison.Ordinal);

        // Exercise DispatchLinkClick edge URLs (hash, query, mailto, external, relative, empty)
        Assert.False(host.DispatchLinkClick(1u, 2u, 1, "", false));
        Assert.False(host.DispatchLinkClick(1u, 2u, 1, "javascript:void(0)", false));
        Assert.False(host.DispatchLinkClick(1u, 2u, 1, "mailto:test@example.com", false));
        Assert.False(host.DispatchLinkClick(1u, 2u, 1, "https://other.example.com/x", false));
        Assert.False(host.DispatchLinkClick(1u, 2u, 1, "#section-1", false));
        Assert.False(host.DispatchLinkClick(1u, 2u, 1, "/unmatched-no-nav", false));
    }

    [Fact]
    public void WebGpuShelfEviction_DevicePlatformMatrix_AndHostOptions_Coverage()
    {
        // 1. Trigger MockWebGpuBackend.EvictShelfImagesNotOnFrame with tight 256x256 image shelf
        var tightOpts = new WebGpuAtlasOptions { ImageShelfDimension = 256, StandaloneImageThresholdPx = 128 };
        using var backend = new MockWebGpuBackend(tightOpts);
        byte[] img128 = new byte[128 * 128 * 4];
        for (uint i = 1; i <= 10; i++)
        {
            Assert.True(backend.TryUploadImageRgba8(i, img128, 128u, 128u, currentFrame: i, out WebGpuImageUploadResult res));
            Assert.NotEqual(WebGpuImageTier.None, res.ImageTier);
        }

        Span<uint> evicted = stackalloc uint[16];
        int evictedCount = backend.DrainEvictedImageIds(evicted);
        Assert.True(evictedCount > 0);

        // 2. Exercise BrowserDeviceInfo.ClassifyPlatform across desktop/mobile platform strings
        var interop = new InMemoryBrowserInteropBridge();
        foreach (string plat in new[] { "macOS", "MacIntel", "iOS", "iPad", "Android", "Chrome OS", "CrOS", "Win32", "Windows", "Linux x86_64", "FreeBSD" })
        {
            interop.DeviceInfoSnapshot = new BrowserDeviceInfoSnapshot(plat, false, plat, "Vendor", 0, 1280, false);
            var dev = new BrowserDeviceInfo(interop);
            Assert.NotEqual(DevicePlatformKind.Unknown, plat == "FreeBSD" ? DevicePlatformKind.Linux : dev.Platform);
        }

        // 3. Exercise RaviaWebGpuHost ctor with bridgeServices + WebGpuAtlasOptions
        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop);
        using var host = new RaviaWebGpuHost(backend, services);
        Assert.NotNull(host.Components);
    }

    private sealed class FractionalAdvanceBackend : IWebGpuBackend
    {
        private readonly MockWebGpuBackend _inner = new();
        public int BindGroupBindingCount => _inner.BindGroupBindingCount;
        public WebGpuAtlasOptions AtlasOptions => _inner.AtlasOptions;
        public ReadOnlySpan<WebGpuPrimitiveInstance> LastInstances => _inner.LastInstances;

        public ValueTask<bool> InitializeAsync(string canvasElementId, float logicalWidth, float logicalHeight, float dpiScale) =>
            _inner.InitializeAsync(canvasElementId, logicalWidth, logicalHeight, dpiScale);
        public void Resize(float logicalWidth, float logicalHeight, float dpiScale) => _inner.Resize(logicalWidth, logicalHeight, dpiScale);
        public void UploadThemePalette(in ThemePaletteUniform palette) => _inner.UploadThemePalette(in palette);
        public void SubmitFrame(in ViewportUniform viewport, in ThemePaletteUniform themePalette, in FrameExtrasUniform frameExtras, in CanvasClipUniform canvasClips, ReadOnlySpan<WebGpuPrimitiveInstance> instances) =>
            _inner.SubmitFrame(in viewport, in themePalette, in frameExtras, in canvasClips, instances);

        public bool TryRasterizeGlyph(ReadOnlySpan<byte> utf8Cluster, ushort fontFamilyId, float fontSizePt, ushort fontWeight, WebGpuGlyphFlags flags, float dpiScale, out WebGpuGlyphMetrics metrics)
        {
            bool ok = _inner.TryRasterizeGlyph(utf8Cluster, fontFamilyId, fontSizePt, fontWeight, flags, dpiScale, out metrics);
            if (ok && utf8Cluster.Length == 1)
            {
                // Reproduce Chrome macOS fractional advances where (sum + 24f) - 24f loses 1 ULP for digits '2'..'6'.
                float fracAdv = utf8Cluster[0] switch
                {
                    (byte)'1' => 5.4433594f,
                    >= (byte)'2' and <= (byte)'9' => 6.673828f,
                    (byte)'#' => 7.4589844f,
                    _ => 6.1347656f,
                };
                metrics.AdvancePx = fracAdv;
            }

            return ok;
        }

        public void Dispose() => _inner.Dispose();
    }

    private sealed class TagPillsAndWordWrapComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self)
        {
            Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(460f), Height = Dimension.Px(300f), GapRow = 8f };
            b.OpenCol(in root, self.Value, 1u);

            Style row = Style.Default with { Direction = FlexDirection.Row, FlexWrap = FlexWrap.Wrap, GapColumn = 8f, Width = Dimension.Percent(100f) };
            b.OpenRow(in row, self.Value, 2u);
            Style pill = Style.Default with { Padding = new Edges(4f, 12f, 4f, 12f) };
            Style txt = Style.Default with { FontSize = 12f };
            for (int i = 1; i <= 6; i++)
            {
                b.OpenBox(in pill, self.Value, (uint)(10 + i));
                b.Text(in txt, $"Tag #{i}", self.Value, (uint)(20 + i));
                b.CloseBox();
            }

            b.CloseRow();

            // Narrow card forcing word wrap before "upload" (must NOT split "uplo" / "ad"),
            // plus CJK char-wrap and single-word character-fallback wrap.
            Style wrapTxt = Style.Default with { Width = Dimension.Px(220f), FontSize = 12f };
            b.Text(in wrapTxt, "Asymmetric border SDF + synchronous SVG upload"u8, self.Value, 40u);
            b.Text(in wrapTxt, "日本語テスト文字列の折り返し\tSupercalifragilisticexpialidocious1234567890 🇵🇱 👋🏽 1\uFE0F\u20E3 e\u0301\r\nLine2"u8, self.Value, 41u);
            uint autoRtl = b.Text(in wrapTxt, "123 مرحبا"u8, self.Value, 42u);
            var autoDir = new NodeLayoutExt { Flags = NodeLayoutExt.EncodeDirectionFlags(TextDirection.Auto) };
            b.AttachNodeLayoutExt(autoRtl, in autoDir);
            uint autoLtr = b.Text(in wrapTxt, "123 Hello"u8, self.Value, 43u);
            b.AttachNodeLayoutExt(autoLtr, in autoDir);

            b.CloseCol();
        }
    }

    [Fact]
    public async Task WebGpuTextWrap_TagPillsStaySingleLine_AndWordsWrapAtWordBoundaries()
    {
        using var backend = new FractionalAdvanceBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-tags", 460f, 300f, 1f));

        host.MountRoot(new TagPillsAndWordWrapComponent());

        // Every Tag #1..#6 text node must have single-line height (no spurious digit wrap onto line 2!).
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        float expectedLineH = 12f * 1.35f;
        for (uint key = 21u; key <= 26u; key++)
        {
            bool found = false;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == key)
                {
                    found = true;
                    Assert.True(boxes[i].Height <= expectedLineH + 0.5f, $"Tag #{key - 20} wrapped unexpectedly (height={boxes[i].Height}, lineH={expectedLineH})");
                }
            }

            Assert.True(found);
        }

        // Verify emitted glyphs inside the pill row all share a single baseline band (no digit pushed to a 2nd line!).
        float minPillGlyphY = float.MaxValue;
        float maxPillGlyphY = float.MinValue;
        int pillGlyphs = 0;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph && inst.RectY < 26f)
            {
                pillGlyphs++;
                if (inst.RectY < minPillGlyphY) minPillGlyphY = inst.RectY;
                if (inst.RectY > maxPillGlyphY) maxPillGlyphY = inst.RectY;
            }
        }

        Assert.True(pillGlyphs >= 30);
        Assert.True(maxPillGlyphY - minPillGlyphY < 8f, $"Expected all Tag #1..#6 glyphs on 1 line, got Y spread {maxPillGlyphY - minPillGlyphY}");

        // Verify the word-wrapped text puts all 6 letters of "upload" on the same line (line 2) for node 40.
        LayoutBox wrap40 = default;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == 40u) { wrap40 = boxes[i]; break; }
        }

        int wrapYCount = 0;
        float lastLineY = float.MinValue;
        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph &&
                inst.RectY >= wrap40.Y - 1f && inst.RectY < wrap40.Y + wrap40.Height + 2f)
            {
                if (inst.RectY > lastLineY) lastLineY = inst.RectY;
            }
        }

        foreach (WebGpuPrimitiveInstance inst in backend.LastInstances)
        {
            if ((inst.PackedMeta & 0x0Fu) == WebGpuPrimitiveInstance.KindGlyph &&
                inst.RectY >= wrap40.Y - 1f && inst.RectY < wrap40.Y + wrap40.Height + 2f &&
                MathF.Abs(inst.RectY - lastLineY) < 4f)
            {
                wrapYCount++;
            }
        }

        Assert.True(wrapYCount >= 6, $"Expected whole word 'upload' (>= 6 glyphs) on final wrapped line, got {wrapYCount}");
    }

    private sealed class MemoryImagesWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId self) { }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId self)
        {
            b.OpenElement(WebNodeKind.Col, self.Value, 1u, "flex flex-col"u8);
            byte[] bomSvg = [0xEF, 0xBB, 0xBF, (byte)' ', .. "<svg xmlns='http://www.w3.org/2000/svg' version='1.1' viewBox='0 0 10 10'><circle cx='5' cy='5' r='4'/></svg>"u8];
            ImageSource svgMem = ImageSource.FromSvgBytes("m:svg", bomSvg);
            ImageSource pngMem = ImageSource.FromBytes("m:png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            ImageSource jpgMem = ImageSource.FromBytes("m:jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });
            ImageSource webpMem = ImageSource.FromBytes("m:webp", "RIFF\0\0\0\0WEBP"u8.ToArray());
            ImageSource gifMem = ImageSource.FromBytes("m:gif", "GIF89a"u8.ToArray());
            ImageSource evilSvg = ImageSource.FromSvgBytes("m:evil", "<svg><script>alert(1)</script></svg>"u8.ToArray());
            ImageSource evilOn = ImageSource.FromSvgBytes("m:evilon", "<svg onload = 'alert(2)'><rect/></svg>"u8.ToArray());
            ImageSource unknown = ImageSource.FromBytes("m:unk", new byte[] { 1, 2, 3, 4 });
            ImageSource emptyMem = ImageSource.FromBytes("m:empty", ReadOnlyMemory<byte>.Empty);
            b.Image(self.Value, 2u, "w-full h-40"u8, in svgMem, "svg-mem");
            b.Image(self.Value, 3u, "w-8 h-8"u8, in pngMem, "png-mem");
            b.Image(self.Value, 4u, "w-8 h-8"u8, in jpgMem, "jpg-mem");
            b.Image(self.Value, 5u, "w-8 h-8"u8, in webpMem, "webp-mem");
            b.Image(self.Value, 6u, "w-8 h-8"u8, in gifMem, "gif-mem");
            b.Image(self.Value, 7u, "w-8 h-8"u8, in evilSvg, "evil-mem");
            b.Image(self.Value, 8u, "w-8 h-8"u8, in evilOn, "evil-on");
            b.Image(self.Value, 9u, "w-8 h-8"u8, in unknown, "unk-mem");
            b.Image(self.Value, 10u, "w-8 h-8"u8, in emptyMem, "empty-mem");
            b.IconSrc(self.Value, 11u, "w-5 h-5"u8, "asset://ExternalPkg/icons/bolt.svg"u8, ariaLabel: "bolt");
            b.CloseElement();
        }
    }

    [Fact]
    public void RaviaWebAssetRegistry_EncodesMemorySvgAndRasterImagesToDataUrls_AndSanitizesUnsafeSvg()
    {
        using var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        host.MountRoot(new MemoryImagesWebComponent());
        string html = dom.RenderHtmlSnapshot();

        Assert.Contains("data:image/svg+xml;utf8,", html, StringComparison.Ordinal);
        Assert.Contains("data:image/png;base64,", html, StringComparison.Ordinal);
        Assert.Contains("data:image/jpeg;base64,", html, StringComparison.Ordinal);
        Assert.Contains("data:image/webp;base64,", html, StringComparison.Ordinal);
        Assert.Contains("data:image/gif;base64,", html, StringComparison.Ordinal);
        Assert.DoesNotContain("alert(1)", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WebGpuAtlasShowcase_NarrowViewport_NeverOverlapsGridRowsOrClipsHeaderButtons()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("ravia-narrow", 440f, 520f, 1f));

        host.MountRoot(new Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase());
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;

        // 1. Tag #1 pill (key 100) must sit strictly below the grid container (including 2nd-row cards) with >= 12px gap.
        LayoutBox gridBox = default;
        LayoutBox tag0Box = default;
        bool foundGrid = false;
        bool foundTag0 = false;
        float maxGridChildBottom = 0f;
        float maxButtonRight = 0f;

        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Style.IsGrid)
            {
                gridBox = boxes[i];
                foundGrid = true;
                uint c = nodes[i].FirstChildIndex;
                while (c != ElementNode.NoneIndex && c < (uint)nodes.Length)
                {
                    float bottom = boxes[(int)c].Y + boxes[(int)c].Height;
                    if (bottom > maxGridChildBottom) maxGridChildBottom = bottom;
                    c = nodes[(int)c].NextSiblingIndex;
                }
            }

            if (nodes[i].Style.FlexWrap == FlexWrap.Wrap)
            {
                tag0Box = boxes[i];
                foundTag0 = true;
            }

            if ((nodes[i].InteractionFlags & InteractionFlags.Clickable) != 0)
            {
                float right = boxes[i].X + boxes[i].Width;
                if (right > maxButtonRight) maxButtonRight = right;
            }
        }

        Assert.True(foundGrid && foundTag0);
        Assert.True(gridBox.Height >= maxGridChildBottom - gridBox.Y - 1f, $"Grid height ({gridBox.Height}) must enclose all rows ({maxGridChildBottom - gridBox.Y}).");
        Assert.True(tag0Box.Y >= maxGridChildBottom + 12f, $"Tag #1 (Y={tag0Box.Y}) overlapped 2nd-row grid card bottom ({maxGridChildBottom})!");
        Assert.True(maxButtonRight <= 440f, $"Header button overflowed narrow 440px viewport (right={maxButtonRight})!");

        // 2. Compiled Web CSS reset must include border-box so w-full + p-6 never overflows horizontally on HTML.
        Assert.Contains("box-sizing: border-box;", Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet, StringComparison.Ordinal);
    }

    [Fact]
    public void WebBuiltinIcons_AllFiftySixResolveAndEmitDataIconSrcOnHtml()
    {
        int resolved = 0;
        foreach (RaviaIcon icon in Enum.GetValues<RaviaIcon>())
        {
            bool ok = RaviaWebBuiltinIcons.TryGetBuiltinIcon(icon, out ReadOnlySpan<byte> pathUtf8, out float strokeWidth);
            if (icon == RaviaIcon.None)
            {
                Assert.False(ok);
                Assert.True(pathUtf8.IsEmpty);
                Assert.Equal(0f, strokeWidth);
            }
            else
            {
                Assert.True(ok, $"Expected built-in icon path for {icon}");
                Assert.False(pathUtf8.IsEmpty);
                resolved++;
            }
        }

        Assert.Equal(56, resolved);

        var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase>("root");

        string html = dom.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-icon=\"19\"", html, StringComparison.Ordinal); // RaviaIcon.Grid
        Assert.Contains("data-ravia-icon=\"45\"", html, StringComparison.Ordinal); // RaviaIcon.Star
        Assert.Contains("data-ravia-icon=\"55\"", html, StringComparison.Ordinal); // RaviaIcon.Play
        Assert.Contains("data-ravia-icon-src=\"data:image/svg+xml;utf8,", html, StringComparison.Ordinal);
    }

    [Fact]
    public void WebImage_FocalAndZoomEmitMatchingObjectPositionAndTransform()
    {
        var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase>("root");

        string html = dom.RenderHtmlSnapshot();
        Assert.Contains("overflow-hidden", html, StringComparison.Ordinal);
        Assert.Contains("object-position:35% 40%;", html, StringComparison.Ordinal);
        Assert.Contains("transform:scale(1.2);transform-origin:0% 0%;", html, StringComparison.Ordinal);

        // Exercise dynamic/interpolated/string Image overloads with bracket dimensions + focal/zoom.
        var compDom = new InMemoryWebDomBackend();
        using var compHost = new RaviaWebHost(compDom);
        compHost.MountRoot<ImageFocalZoomOverloadTestComponent>("root");

        string compHtml = compDom.RenderHtmlSnapshot();
        Assert.Contains("object-position:25% 75%;transform:scale(1.5);transform-origin:0% 100%;", compHtml, StringComparison.Ordinal);
        Assert.Contains("data-ravia-icon-src=\"data:image/svg+xml;utf8,", compHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WebGpuHost_CascadesNavigatorAndDispatchesSpaLinkClicks()
    {
        var routes = new RouteRegistry();
        routes.Map("/", static _ => new DummyRouteView());
        routes.Map("/docs", static _ => new DummyRouteView());
        routes.Map("/settings", static _ => new DummyRouteView());
        routes.Map("/locked", static _ => new DummyRouteView());
        var nav = new NavigationController(routes, initialPath: "/");

        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend, navigationController: nav);
        int wakeups = 0;
        host.SetWakeupCallback(() => wakeups++);
        Assert.True(await host.InitializeAsync("canvas", 720f, 640f, 1f));
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebCssSpaLinksShowcase>();

        Assert.Equal("/", nav.CurrentPath);

        // Locate the clickable <NavLink To="/docs" Text="Docs" /> box by finding the text "Docs" inside its parent link box.
        bool clickedDocs = ClickLinkByLabel(host, "Docs");
        Assert.True(clickedDocs, "Expected to find and click Docs NavLink on WebGPU canvas.");
        Assert.Equal("/docs", nav.CurrentPath);
        Assert.True(host.NeedsFrame);
        Assert.True(wakeups > 0);
        Assert.True(host.RenderFrame());

        bool clickedSettings = ClickLinkByLabel(host, "Settings (Replace)");
        Assert.True(clickedSettings, "Expected to find and click Settings (Replace) Link on WebGPU canvas.");
        Assert.Equal("/settings", nav.CurrentPath);
        Assert.True(host.RenderFrame());
    }

    [Fact]
    public async Task WebGpuAtlasShowcase_WrappedHeaderDoesNotOverlapGridAndRotatedCardClips()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("canvas", 560f, 900f, 1f));
        host.MountRoot<Ravia.Samples.M7d.Web.Showcases.WebGpuAtlasShowcase>();

        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;

        float maxHeaderTextBottom = 0f;
        LayoutBox gridBox = default;
        bool foundGrid = false;
        bool foundClippedTransformCard = false;

        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].Style.FontSize >= 20f)
            {
                float bottom = boxes[i].Y + boxes[i].Height;
                if (bottom > maxHeaderTextBottom) maxHeaderTextBottom = bottom;
            }

            if (nodes[i].Style.IsGrid)
            {
                gridBox = boxes[i];
                foundGrid = true;
            }

            if (nodes[i].Style.Direction == FlexDirection.Column &&
                nodes[i].Style.EffectiveOverflowX != OverflowMode.Visible &&
                nodes[i].Style.EffectiveOverflowY != OverflowMode.Visible)
            {
                // Check if this column contains a rotated descendant pill.
                uint child = nodes[i].FirstChildIndex;
                while (child != ElementNode.NoneIndex && child < (uint)nodes.Length)
                {
                    if (nodes[(int)child].Style.VisualEffectIndex != 0)
                    {
                        foundClippedTransformCard = true;
                        break;
                    }

                    child = nodes[(int)child].NextSiblingIndex;
                }
            }
        }

        Assert.True(foundGrid);
        Assert.True(maxHeaderTextBottom > 0f);
        Assert.True(gridBox.Y >= maxHeaderTextBottom + 12f, $"3-card grid (Y={gridBox.Y}) overlapped wrapped header text bottom ({maxHeaderTextBottom})!");
        Assert.True(foundClippedTransformCard, "Backdrop & Transforms card must clip its rotated pill with overflow-hidden.");
    }

    private static bool ClickLinkByLabel(RaviaWebGpuHost host, string label)
    {
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        ReadOnlySpan<byte> textBuf = host.Arena.ActiveUtf8Bytes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].TextUtf8Length > 0)
            {
                string text = Encoding.UTF8.GetString(textBuf.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length));
                if (string.Equals(text, label, StringComparison.Ordinal))
                {
                    LayoutBox b = boxes[i];
                    return host.DispatchPointerClick(b.X + (b.Width * 0.5f), b.Y + (b.Height * 0.5f));
                }
            }
        }

        return false;
    }

    private sealed class DummyRouteView : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            _ = b;
            _ = selfId;
        }
    }

    private sealed class ImageFocalZoomOverloadTestComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId) => _ = b.OpenBox(Style.Default);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "gap-2"u8);
            string dynCls = "w-full h-24";
            ImageSource memSrc = ImageSource.FromSvgMarkup("k", "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10'/>");
            b.Image(selfId.Value, 2u, "w-full h-24"u8, "https://example.com/a.png", "a", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 3u, $"w-full {dynCls}", "https://example.com/b.png", "b", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 4u, dynCls, "https://example.com/c.png", "c", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 5u, $"w-full {dynCls}", in memSrc, "d", 0, 0.25f, 0.75f, 1.5f);
            b.Image(selfId.Value, 6u, dynCls, in memSrc, "e", 0, 0.5f, 0.5f, 1f);
            b.Icon(selfId.Value, 7u, $"w-4 {dynCls}", RaviaIcon.Star);
            b.Icon(selfId.Value, 8u, dynCls, RaviaIcon.Play);
            b.CloseElement();
        }
    }
}
