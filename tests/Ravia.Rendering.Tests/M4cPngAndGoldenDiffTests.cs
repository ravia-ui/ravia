using System.Buffers.Binary;
using System.IO.Compression;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4cPngAndGoldenDiffTests
{
    private sealed class VisualDemoRoot : RaviaComponent
    {
        public bool HighlightAccent { get; set; }
        public string Secret { get; set; } = "s3cr3t";
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint rootIdx = b.OpenBox(in root, selfId.Value, 1u);
            b.SetTestId(rootIdx, selfId.Value, 1u, "demo-root");

            Style card = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(60f),
                BorderRadius = Corners.All(8f),
                Background = HighlightAccent
                    ? ColorToken.FromRgba(0xE1, 0x1D, 0x48, 0xFF)
                    : ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint cardIdx = b.Box(in card, selfId.Value, 2u);
            b.SetTestId(cardIdx, selfId.Value, 2u, "demo-card");

            Style pwdStyle = Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(36f),
                Padding = Edges.All(6f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint pwdIdx = b.TextInput(
                in pwdStyle,
                Secret,
                hasControlledValue: true,
                placeholderUtf8: "Password"u8,
                isPassword: true,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 3u,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 0);
            b.SetTestId(pwdIdx, selfId.Value, 3u, "pwd-field");

            b.CloseBox();
        }
    }

    private sealed class SolidGpuViewport : IGpuViewport
    {
        public int RenderCount { get; private set; }
        public GpuViewportOptions Options => GpuViewportOptions.Default;

        public void Render(ref GpuViewportRenderContext context)
        {
            RenderCount++;
            context.Clear(0.1f, 0.6f, 0.9f, 1f);
        }
    }

    private sealed class ViewportSceneRoot(SolidGpuViewport vp) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);
            Style vpStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(80f) };
            uint vpIdx = b.OpenGpuViewport(in vpStyle, vp, selfId.Value, 2u, InteractionFlags.None, 0);
            b.SetTestId(vpIdx, selfId.Value, 2u, "custom-vp");
            b.CloseGpuViewport();
            b.CloseBox();
        }
    }

    [Fact]
    public void PngCodec_RoundTripsRgba8_AndDecodesAllBitDepthsColorTypesAndFilters_AndRejectsCorruption()
    {
        // 1. Round-trip straight RGBA8 image + Crop/ReadPixel helpers.
        const int w = 13;
        const int h = 9;
        byte[] pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = ((y * w) + x) * 4;
                pixels[i] = (byte)(x * 19);
                pixels[i + 1] = (byte)(y * 27);
                pixels[i + 2] = (byte)((x + y) * 11);
                pixels[i + 3] = (byte)(200 + (x % 55));
            }
        }

        var original = new RgbaImage(w, h, pixels);
        byte[] encoded = PngCodec.EncodeRgba8(original);
        RgbaImage decoded = PngCodec.Decode(encoded);
        Assert.Equal(w, decoded.Width);
        Assert.Equal(h, decoded.Height);
        Assert.Equal(pixels, decoded.Pixels);
        Assert.Equal(original.ReadPixel(5, 4), decoded.ReadPixel(5, 4));
        RgbaImage cropped = decoded.Crop(2, 2, 4, 3);
        Assert.Equal(4, cropped.Width);
        Assert.Equal(3, cropped.Height);
        Assert.Equal(decoded.ReadPixel(2, 2), cropped.ReadPixel(0, 0));

        // 2. Test all 5 scanline filters (None, Sub, Up, Average, Paeth) on RGBA8.
        foreach (byte filter in new byte[] { 0, 1, 2, 3, 4 })
        {
            byte[] png = BuildSyntheticPng(4, 3, bitDepth: 8, colorType: 6, filter, [
                10, 20, 30, 255,  40, 50, 60, 255,  70, 80, 90, 255,  100, 110, 120, 255,
                15, 25, 35, 200,  45, 55, 65, 210,  75, 85, 95, 220,  105, 115, 125, 230,
                5, 15, 25, 255,   35, 45, 55, 255,  65, 75, 85, 255,   95, 105, 115, 255,
            ]);
            RgbaImage img = PngCodec.Decode(png);
            Assert.Equal((10, 20, 30, 255), img.ReadPixel(0, 0));
            Assert.Equal((105, 115, 125, 230), img.ReadPixel(3, 1));
            Assert.Equal((95, 105, 115, 255), img.ReadPixel(3, 2));
        }

        // 3. Grayscale 1-bit, 2-bit, 4-bit, 8-bit (+ tRNS), 16-bit.
        byte[] g1 = BuildSyntheticPng(8, 1, bitDepth: 1, colorType: 0, filter: 0, [0b1010_0101]);
        RgbaImage imgG1 = PngCodec.Decode(g1);
        Assert.Equal((255, 255, 255, 255), imgG1.ReadPixel(0, 0));
        Assert.Equal((0, 0, 0, 255), imgG1.ReadPixel(1, 0));

        byte[] g2 = BuildSyntheticPng(4, 1, bitDepth: 2, colorType: 0, filter: 0, [0b00_01_10_11]);
        RgbaImage imgG2 = PngCodec.Decode(g2);
        Assert.Equal((0, 0, 0, 255), imgG2.ReadPixel(0, 0));
        Assert.Equal((85, 85, 85, 255), imgG2.ReadPixel(1, 0));
        Assert.Equal((170, 170, 170, 255), imgG2.ReadPixel(2, 0));
        Assert.Equal((255, 255, 255, 255), imgG2.ReadPixel(3, 0));

        byte[] g4 = BuildSyntheticPng(2, 1, bitDepth: 4, colorType: 0, filter: 0, [0x0F]);
        RgbaImage imgG4 = PngCodec.Decode(g4);
        Assert.Equal((0, 0, 0, 255), imgG4.ReadPixel(0, 0));
        Assert.Equal((255, 255, 255, 255), imgG4.ReadPixel(1, 0));

        byte[] g8Trns = BuildSyntheticPng(2, 1, bitDepth: 8, colorType: 0, filter: 0, [10, 200], trns: [0, 10]);
        RgbaImage imgG8 = PngCodec.Decode(g8Trns);
        Assert.Equal((10, 10, 10, 0), imgG8.ReadPixel(0, 0));
        Assert.Equal((200, 200, 200, 255), imgG8.ReadPixel(1, 0));

        byte[] g16 = BuildSyntheticPng(1, 1, bitDepth: 16, colorType: 0, filter: 0, [0x80, 0x00]);
        Assert.Equal((128, 128, 128, 255), PngCodec.Decode(g16).ReadPixel(0, 0));

        // 4. RGB 8-bit (+ tRNS) & 16-bit.
        byte[] rgb8 = BuildSyntheticPng(2, 1, bitDepth: 8, colorType: 2, filter: 0, [1, 2, 3, 250, 100, 50], trns: [0, 1, 0, 2, 0, 3]);
        RgbaImage imgRgb8 = PngCodec.Decode(rgb8);
        Assert.Equal((1, 2, 3, 0), imgRgb8.ReadPixel(0, 0));
        Assert.Equal((250, 100, 50, 255), imgRgb8.ReadPixel(1, 0));

        byte[] rgb16 = BuildSyntheticPng(1, 1, bitDepth: 16, colorType: 2, filter: 0, [0xAA, 0x00, 0x55, 0x00, 0xFF, 0x00]);
        Assert.Equal((0xAA, 0x55, 0xFF, 255), PngCodec.Decode(rgb16).ReadPixel(0, 0));

        // 5. Indexed PLTE + tRNS (4-bit).
        byte[] plte = [255, 0, 0, 0, 255, 0, 0, 0, 255];
        byte[] idx4 = BuildSyntheticPng(2, 1, bitDepth: 4, colorType: 3, filter: 0, [0x01], plte: plte, trns: [128, 255]);
        RgbaImage imgIdx = PngCodec.Decode(idx4);
        Assert.Equal((255, 0, 0, 128), imgIdx.ReadPixel(0, 0));
        Assert.Equal((0, 255, 0, 255), imgIdx.ReadPixel(1, 0));

        // 6. Grayscale+Alpha 8-bit & 16-bit, RGBA 16-bit.
        byte[] ga8 = BuildSyntheticPng(1, 1, bitDepth: 8, colorType: 4, filter: 0, [77, 180]);
        Assert.Equal((77, 77, 77, 180), PngCodec.Decode(ga8).ReadPixel(0, 0));
        byte[] ga16 = BuildSyntheticPng(1, 1, bitDepth: 16, colorType: 4, filter: 0, [0x44, 0x00, 0x99, 0x00]);
        Assert.Equal((0x44, 0x44, 0x44, 0x99), PngCodec.Decode(ga16).ReadPixel(0, 0));
        byte[] rgba16 = BuildSyntheticPng(1, 1, bitDepth: 16, colorType: 6, filter: 0, [0x11, 0x00, 0x22, 0x00, 0x33, 0x00, 0x44, 0x00]);
        Assert.Equal((0x11, 0x22, 0x33, 0x44), PngCodec.Decode(rgba16).ReadPixel(0, 0));

        // 7. Reject invalid signature, truncated stream, corrupted CRC, and interlaced PNG.
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode("not-a-png"u8));
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(encoded.AsSpan(0, 20)));
        byte[] badCrc = (byte[])encoded.Clone();
        badCrc[16] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(badCrc));

        byte[] interlaced = BuildSyntheticPng(2, 2, bitDepth: 8, colorType: 6, filter: 0, new byte[16], interlace: 1);
        Assert.Throws<NotSupportedException>(() => PngCodec.Decode(interlaced));

        // 8. Corrupted zlib Adler-32 footer (inside a valid PNG chunk CRC) MUST be rejected by read-to-EOF check.
        byte[] badAdler = BuildSyntheticPngWithCorruptZlibFooter(2, 1, [255, 0, 0, 255, 0, 255, 0, 255]);
        Assert.Throws<InvalidDataException>(() => PngCodec.Decode(badAdler));

        // 9. ImageDiffer IgnoreRegions uses half-open [X, Right) x [Y, Bottom) bounds (10x10 ignores 0..9, NOT x=10).
        byte[] expectedBuf = new byte[12 * 12 * 4];
        byte[] actualBuf = new byte[12 * 12 * 4];
        actualBuf[((0 * 12) + 9) * 4] = 255; // Inside [0, 10) -> ignored
        actualBuf[((0 * 12) + 10) * 4] = 255; // At x=10 (Right edge) -> MUST be evaluated and flagged!
        var expImg = new RgbaImage(12, 12, expectedBuf);
        var actImg = new RgbaImage(12, 12, actualBuf);
        ImageDiffReport edgeReport = ImageDiffer.Compare(expImg, actImg, new ImageDiffOptions
        {
            MaxChannelDelta = 0,
            MaxDiffPixelRatio = 0.0,
            IgnoreRegions = [new UiRect(0f, 0f, 10f, 10f)],
        });
        Assert.False(edgeReport.Passed);
        Assert.Equal(1, edgeReport.DiffPixelCount);
        Assert.Equal((12 * 12) - (10 * 10), edgeReport.EvaluatedPixelCount);

        // 10. Combined diff canvas overflow guard rejects mismatched dimensions whose maxW*maxH*4 / side-by-side would overflow int32.
        var wide = new RgbaImage(32768, 1, new byte[32768 * 4]);
        var tall = new RgbaImage(1, 32768, new byte[32768 * 4]);
        Assert.Throws<InvalidOperationException>(() => ImageDiffer.Compare(wide, tall));
    }

    [Fact]
    public async Task GoldenAndMockupDiffing_GeneratesHeatmapSideBySideAndPasswordMaskedLayoutJson()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia_m4c_golden_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string goldenPath = Path.Combine(tempDir, "goldens", "demo.png");
            string failureDir = Path.Combine(tempDir, "diffs");

            using RaviaTestHost<VisualDemoRoot> host = RaviaTestHost.Create(
                new VisualDemoRoot(),
                new RaviaTestHostOptions { LogicalWidth = 240f, LogicalHeight = 160f, DpiScale = 1f });

            // Missing golden throws with instructions & writes .actual.png + .layout.json.
            RaviaAssertionException missingEx = await Assert.ThrowsAsync<RaviaAssertionException>(() =>
                host.AssertMatchesGoldenAsync(goldenPath, new GoldenDiffOptions { FailureArtifactDirectory = failureDir }));
            Assert.Contains("RAVIA_UPDATE_GOLDENS=1", missingEx.Message, StringComparison.Ordinal);
            Assert.Equal(2, missingEx.ArtifactPaths.Count);
            Assert.All(missingEx.ArtifactPaths, p => Assert.True(File.Exists(p)));

            // Verify password masking in Layout Geometry JSON (plaintext "s3cr3t" MUST NOT appear!).
            string json = File.ReadAllText(missingEx.ArtifactPaths[1]);
            Assert.DoesNotContain("s3cr3t", json, StringComparison.Ordinal);
            UiTreeSnapshot roundTripped = LayoutGeometryJson.Deserialize(json);
            UiTreeNode? pwdNode = FindNodeByTestId(roundTripped.Roots, "pwd-field");
            Assert.NotNull(pwdNode);
            Assert.True(pwdNode.IsPassword);
            Assert.Equal("\u2022\u2022\u2022\u2022\u2022\u2022", pwdNode.Text);
            Assert.Equal(240f, roundTripped.LogicalWidth);
            Assert.True(roundTripped.TotalNodeCount >= 3);

            // UpdateMode = true creates baseline cleanly.
            ImageDiffReport created = await host.AssertMatchesGoldenAsync(
                goldenPath,
                new GoldenDiffOptions { UpdateMode = true });
            Assert.True(created.Passed);
            Assert.True(File.Exists(goldenPath));

            // Identical render passes.
            ImageDiffReport matched = await host.AssertMatchesGoldenAsync(
                goldenPath,
                new GoldenDiffOptions { MaxChannelDelta = 0, MaxDiffPixelRatio = 0.0 });
            Assert.True(matched.Passed);
            Assert.Equal(0, matched.DiffPixelCount);
            Assert.True(double.IsPositiveInfinity(matched.Psnr));

            // Mutate card color -> golden mismatch emits .actual.png, .diff.png, .side-by-side.png, .layout.json.
            host.Root.HighlightAccent = true;
            host.Root.NotifyChanged();
            _ = host.Pump();

            RaviaAssertionException mismatchEx = await Assert.ThrowsAsync<RaviaAssertionException>(() =>
                host.AssertMatchesGoldenAsync(goldenPath, new GoldenDiffOptions
                {
                    MaxChannelDelta = 2,
                    MaxDiffPixelRatio = 0.001,
                    FailureArtifactDirectory = failureDir,
                }));
            Assert.Equal(4, mismatchEx.ArtifactPaths.Count);
            Assert.All(mismatchEx.ArtifactPaths, p => Assert.True(File.Exists(p)));

            // Verify .diff.png heatmap actually highlights changed card pixels (vivid red) and dims unchanged background.
            RgbaImage diffImg = RgbaImage.LoadPng(mismatchEx.ArtifactPaths[1]);
            (byte dr, byte dg, byte db, byte da) = diffImg.ReadPixel(40, 40);
            Assert.True(dr > 200 && dg < 100 && db < 100 && da == 255, $"Expected red heatmap at (40,40), got ({dr},{dg},{db},{da}).");
            (byte ur, byte ug, byte ub, byte ua) = diffImg.ReadPixel(2, 2);
            Assert.True(ur == ug && ug == ub && ua == 255, $"Expected dimmed grayscale at (2,2), got ({ur},{ug},{ub},{ua}).");

            // CompareAgainstMockupAsync with IgnoreRegions covering the card passes cleanly!
            ImageDiffReport mockupWithIgnore = await host.CompareAgainstMockupAsync(
                goldenPath,
                new MockupDiffOptions
                {
                    MaxChannelDelta = 2,
                    MaxDiffPixelRatio = 0.0,
                    IgnoreRegions = [new UiRect(12f, 12f, 170f, 70f)],
                    OutputArtifactDirectory = Path.Combine(tempDir, "mockup-out"),
                    ArtifactName = "demo-mockup",
                });
            Assert.True(mockupWithIgnore.Passed);
            Assert.Equal(0, mockupWithIgnore.DiffPixelCount);
            Assert.True(File.Exists(Path.Combine(tempDir, "mockup-out", "demo-mockup.diff.png")));

            // Verify HiDPI (DpiScale = 2f) CompareAgainstMockupAsync scales logical-pt IgnoreRegions to physical pixels.
            string hiDpiGolden = Path.Combine(tempDir, "goldens", "demo-2x.png");
            await host.SetViewportAsync(240f, 160f, dpiScale: 2f);
            host.Root.HighlightAccent = false;
            host.Root.NotifyChanged();
            _ = host.Pump();
            _ = await host.AssertMatchesGoldenAsync(hiDpiGolden, new GoldenDiffOptions { UpdateMode = true });

            host.Root.HighlightAccent = true;
            host.Root.NotifyChanged();
            _ = host.Pump();

            ImageDiffReport hiDpiWithoutIgnore = await host.CompareAgainstMockupAsync(
                hiDpiGolden,
                new MockupDiffOptions { MaxChannelDelta = 2, MaxDiffPixelRatio = 0.0 });
            Assert.False(hiDpiWithoutIgnore.Passed);
            Assert.Equal(480, hiDpiWithoutIgnore.ActualWidth);
            Assert.Equal(320, hiDpiWithoutIgnore.ActualHeight);

            ImageDiffReport hiDpiWithLogicalIgnore = await host.CompareAgainstMockupAsync(
                hiDpiGolden,
                new MockupDiffOptions
                {
                    MaxChannelDelta = 2,
                    MaxDiffPixelRatio = 0.0,
                    IgnoreRegions = [new UiRect(12f, 12f, 170f, 70f)],
                });
            Assert.True(hiDpiWithLogicalIgnore.Passed);
            Assert.Equal(0, hiDpiWithLogicalIgnore.DiffPixelCount);

            // Paired PNG + Layout Geometry JSON dump helper (and compact JSON round-trip).
            (string pngPath, string layoutJsonPath) = await host.SaveArtifactBundleAsync(Path.Combine(tempDir, "bundle"), "snap");
            Assert.True(File.Exists(pngPath));
            Assert.True(File.Exists(layoutJsonPath));
            string compactJson = LayoutGeometryJson.Serialize(host.GetTree(), indented: false);
            Assert.DoesNotContain("\n", compactJson, StringComparison.Ordinal);
            Assert.Equal(host.GetTree().TotalNodeCount, LayoutGeometryJson.Deserialize(compactJson).TotalNodeCount);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task LazyGpuActivation_PreparesGpuViewportAndSurvivesViewportResize()
    {
        var vp = new SolidGpuViewport();
        using RaviaTestHost<ViewportSceneRoot> host = RaviaTestHost.Create(
            new ViewportSceneRoot(vp),
            new RaviaTestHostOptions
            {
                LogicalWidth = 180f,
                LogicalHeight = 140f,
                DpiScale = 1f,
                EnableGpuRendering = false,
            });

        // Lazy mode: GPU not yet initialized before first screenshot.
        Assert.Equal(0, vp.RenderCount);

        RgbaImage first = await host.CaptureScreenshotAsync();
        Assert.Equal(180, first.Width);
        Assert.Equal(140, first.Height);
        Assert.True(vp.RenderCount >= 1);

        // Resize viewport from 180x140@1x -> 240x160@2x (480x320 physical pixels) and capture PNG bytes.
        await host.SetViewportAsync(240f, 160f, dpiScale: 2f);
        byte[] pngBytes = await host.CapturePngAsync();
        RgbaImage resized = PngCodec.Decode(pngBytes);
        Assert.Equal(480, resized.Width);
        Assert.Equal(320, resized.Height);
    }

    private static byte[] BuildSyntheticPng(
        int width,
        int height,
        byte bitDepth,
        byte colorType,
        byte filter,
        byte[] rawPixelRows,
        byte[]? plte = null,
        byte[]? trns = null,
        byte interlace = 0)
    {
        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 4 };
        int bpp = Math.Max(1, ((channels * bitDepth) + 7) / 8);
        int stride = ((width * channels * bitDepth) + 7) / 8;

        byte[] filtered = new byte[height * (1 + stride)];
        for (int y = 0; y < height; y++)
        {
            int dst = y * (1 + stride);
            int src = y * stride;
            int prev = (y - 1) * stride;
            filtered[dst] = filter;
            for (int i = 0; i < stride; i++)
            {
                byte cur = rawPixelRows[src + i];
                int left = i >= bpp ? rawPixelRows[src + i - bpp] : 0;
                int up = y > 0 ? rawPixelRows[prev + i] : 0;
                int upLeft = (y > 0 && i >= bpp) ? rawPixelRows[prev + i - bpp] : 0;
                filtered[dst + 1 + i] = filter switch
                {
                    0 => cur,
                    1 => unchecked((byte)(cur - left)),
                    2 => unchecked((byte)(cur - up)),
                    3 => unchecked((byte)(cur - ((left + up) >> 1))),
                    4 => unchecked((byte)(cur - Paeth(left, up, upLeft))),
                    _ => cur,
                };
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(filtered, 0, filtered.Length);
        }

        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = interlace;
        WriteChunk(ms, "IHDR"u8, ihdr);
        if (plte is not null) WriteChunk(ms, "PLTE"u8, plte);
        if (trns is not null) WriteChunk(ms, "tRNS"u8, trns);
        WriteChunk(ms, "IDAT"u8, compressed.ToArray());
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
    }

    private static void WriteChunk(Stream s, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> hdr = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(hdr[0..4], data.Length);
        type.CopyTo(hdr[4..8]);
        s.Write(hdr);
        if (!data.IsEmpty) s.Write(data);

        uint crc = 0xFFFF_FFFFu;
        foreach (byte b in type) crc = UpdateCrc(crc, b);
        foreach (byte b in data) crc = UpdateCrc(crc, b);
        crc ^= 0xFFFF_FFFFu;
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, crc);
        s.Write(crcBuf);
    }

    private static byte[] BuildSyntheticPngWithCorruptZlibFooter(int width, int height, byte[] rawPixels)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(ms, "IHDR"u8, ihdr);

        using var zOut = new MemoryStream();
        using (var zlib = new ZLibStream(zOut, CompressionLevel.Fastest, leaveOpen: true))
        {
            int stride = rawPixels.Length / height;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rawPixels, y * stride, stride);
            }
        }

        byte[] idat = zOut.ToArray();
        idat[^1] ^= 0xFF; // Flip Adler-32 trailer byte while keeping valid PNG chunk CRC!
        WriteChunk(ms, "IDAT"u8, idat);
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static UiTreeNode? FindNodeByTestId(IReadOnlyList<UiTreeNode> nodes, string testId)
    {
        foreach (UiTreeNode node in nodes)
        {
            if (string.Equals(node.TestId, testId, StringComparison.Ordinal))
            {
                return node;
            }

            UiTreeNode? found = FindNodeByTestId(node.Children, testId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static uint UpdateCrc(uint crc, byte b)
    {
        crc ^= b;
        for (int k = 0; k < 8; k++)
        {
            crc = (crc & 1u) != 0 ? (0xEDB8_8320u ^ (crc >> 1)) : (crc >> 1);
        }

        return crc;
    }
}
