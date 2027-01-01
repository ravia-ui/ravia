using System.Buffers.Binary;
using System.IO.Compression;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Samples.M2a2.Tests;

public sealed class LaneAW4ImagePlaceholderTests
{
    private const string LandscapeThumbHash = "4CcGbJaAh4dyiIh4eHeGgKcHiA==";
    private const string PortraitThumbHash = "3XUFTApwR4eHeIeHd4iGjzcIeA==";
    private const string CanonicalBlurHash = "LEHV6nWB2yk8pyo0adR*.7kCMdnj";

    [Fact]
    public async Task FluentOverloads_LiteralBgFade_FailedLoadKeepsPlaceholder_AndM2a2PreviewRenderCleanly()
    {
        byte[] greenPng = CreateSolidPng(32, 32, 40, 220, 60, 255);
        var gateOk = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateFail = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetcher = new GatedFetcher(u => u.EndsWith("/ok.png", StringComparison.Ordinal) ? gateOk.Task : gateFail.Task);

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(200, 200);
        using var images = new ImageCacheManager(ctx, remoteFetcherFactory: () => fetcher);
        var host = new ComponentHost();
        host.AttachPlatformServices(textMetrics: null, clipboard: null, images: images);

        // 1. Literal placeholderBackground fades via 1 - t^3 + FrameBuilderFluentExtensions.Image + M5a2 overloads work.
        var comp = new FluentAndErrorTestComponent
        {
            OkSource = ImageSource.FromUri("https://test.ravia/ok.png"),
            FailSource = ImageSource.FromUri("https://test.ravia/fail.png"),
        };
        _ = host.MountRoot(comp);
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        _ = headless.RenderFrame(ctx, arena);

        // Complete ok.png (triggers literal-bg cross-fade) and fail fail.png (keeps synthetic placeholder visible).
        gateOk.SetResult(greenPng);
        gateFail.SetResult(null);
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && (images.PendingDecodeCount > 0 || !images.HasPendingCompletions))
        {
            await Task.Delay(5);
        }

        _ = images.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        Assert.Equal(1, host.Animations.ActiveCount);

        // Step mid-fade: literal placeholderBackground alpha attenuates below 255.
        for (int s = 0; s < 4; s++)
        {
            host.Animations.Step(0.016f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        ColorToken litBg = arena.ActiveNodes[1].Style.Background;
        Assert.True(litBg.IsLiteral);
        byte litAlpha = (byte)(litBg.LiteralRgba8 & 0xFFu);
        Assert.InRange(litAlpha, (byte)1, (byte)250);

        // Failed image node (index 2) keeps synthetic BlurHash placeholder handle attached.
        ushort failExtIdx = arena.ActiveNodeExtIndices[2];
        Assert.NotEqual((ushort)0, failExtIdx);
        NodeExt failExt = arena.ActiveNodeExts[failExtIdx - 1];
        Assert.True(failExt.ImagePlaceholderHandle.IsValid);
        Assert.True(failExt.ImageIsSyntheticPlaceholder);
        Assert.False(failExt.HasImageCrossfade);

        // 2. Empty source with valid ThumbHash still stages placeholder cleanly.
        Assert.True(arena.ActiveNodeExtIndices[3] != 0);
        Assert.True(arena.ActiveNodeExts[arena.ActiveNodeExtIndices[3] - 1].ImagePlaceholderHandle.IsValid);

        // 3. Constraint-only change after HasPresentedReady == true holds LastHandle without re-fading.
        for (int s = 0; s < 14; s++)
        {
            host.Animations.Step(0.020f, host);
            RenderHostFrame(host, arena, 200f, 200f, 1f);
        }

        Assert.Equal(0, host.Animations.ActiveCount);
        ImageHandle settledHandle = arena.ActiveNodes[1].ImageHandle;
        Assert.True(settledHandle.IsValid);
        comp.DecodeConstraint = new ImageDecodeConstraint(256, 256, 256);
        comp.MarkDirty();
        RenderHostFrame(host, arena, 200f, 200f, 1f);
        Assert.Equal(settledHandle, arena.ActiveNodes[1].ImageHandle);
        Assert.Equal(0, host.Animations.ActiveCount);

        // 4. M11dThumbHashShowcase preview factory mounts & renders cleanly in SynchronousMode (0 animations, 0 B steady-state GC).
        using var ctxPreview = new RaviaGpuContext();
        using var previewImages = new ImageCacheManager(ctxPreview) { SynchronousMode = true };
        var previewHost = new ComponentHost();
        previewHost.AttachPlatformServices(textMetrics: null, clipboard: null, images: previewImages);
        var preview = (M11dThumbHashShowcase)M11dThumbHashShowcase.CreateGalleryPreview();
        preview.Host = previewHost;
        ComponentId previewId = previewHost.MountRoot(preview);
        RenderHostFrame(previewHost, arena, 1024f, 640f, 1f);
        _ = headless.RenderFrame(ctxPreview, arena);
        Assert.Equal(0, previewHost.Animations.ActiveCount);
        Assert.True(previewImages.PlaceholderEntryCount >= 4);

        // Warm up steady-state re-render, then assert 0 B GC allocation (verifies inline ArenaUtf8 telemetry).
        previewHost.MarkComponentDirty(previewId);
        RenderHostFrame(previewHost, arena, 1024f, 640f, 1f);
        long previewGcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            previewHost.MarkComponentDirty(previewId);
            RenderHostFrame(previewHost, arena, 1024f, 640f, 1f);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - previewGcBefore);
    }

    private sealed class FluentAndErrorTestComponent : RaviaComponent
    {
        public ImageSource OkSource { get; set; }
        public ImageSource FailSource { get; set; }
        public ImageDecodeConstraint DecodeConstraint { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
            b.OpenCol(in root, selfId.Value, 1u);

            ImageSource ok = OkSource;
            ImageDecodeConstraint dc = DecodeConstraint;
            Style s1 = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
            _ = b.Image(
                in s1,
                in ok,
                in dc,
                fitOverride: ImageFit.Cover,
                placeholderBackground: ColorToken.FromRgba(120, 120, 120, 255),
                componentId: selfId.Value,
                stableKey: 301u,
                thumbHash: LandscapeThumbHash,
                transitionMs: 180);

            ImageSource fail = FailSource;
            ImageCrop crop = new(0.5f, 0.5f, 1.2f);
            _ = b.Image(
                in s1,
                in fail,
                in crop,
                fitOverride: ImageFit.Cover,
                placeholderBackground: ColorToken.FromRgba(80, 80, 80, 255),
                componentId: selfId.Value,
                stableKey: 302u,
                blurHash: CanonicalBlurHash,
                transitionMs: 180);

            ImageSource empty = ImageSource.None;
            _ = b.Image(
                in s1,
                in empty,
                componentId: selfId,
                stableKey: 303u,
                thumbHash: PortraitThumbHash,
                transitionMs: 180);

            b.CloseCol();
        }
    }

    private static void RenderHostFrame(ComponentHost host, FrameArena arena, float width, float height, float dpi = 1f)
    {
        host.BeginRenderFrame();
        InteractionSnapshot interaction = default;
        FrameBuilder fb = arena.BeginFrame(width, height, dpi, in interaction, host);
        host.RenderRoot(ref fb, host.RootId);
        host.PruneUnvisitedChildren();
    }

    private static byte[] CreateSolidPng(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = a;
        }

        using var ms = new MemoryStream(width * height + 128);
        ms.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WritePngChunk(ms, "IHDR"u8, ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            int stride = width * 4;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WritePngChunk(ms, "IDAT"u8, idatMs.GetBuffer().AsSpan(0, (int)idatMs.Length));
        WritePngChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        output.Write(len);
        output.Write(type);
        output.Write(data);

        uint crc = 0xFFFF_FFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc ^ 0xFFFF_FFFFu);
        output.Write(len);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : crc >> 1;
            }
        }

        return crc;
    }

    private sealed class GatedFetcher(Func<string, Task<byte[]?>> resolver) : IImageFetcher
    {
        public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
        {
            if (source.Kind != ImageSourceKind.Uri || string.IsNullOrEmpty(source.Location))
            {
                return null;
            }

            byte[]? bytes = await resolver(source.Location).ConfigureAwait(false);
            if (bytes is null || bytes.Length == 0 || bytes.Length > maxBytes)
            {
                return null;
            }

            var buf = new UnmanagedByteBuffer(bytes.Length);
            if (!buf.TryAppend(bytes, maxBytes))
            {
                buf.Dispose();
                return null;
            }

            return buf;
        }
    }
}
