using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class Alpha3GapsTests
{
    // ── G16: <Image Gapless="true"> & TryGetNaturalSize (0 B GC) ─────────────────────────────

    [Fact]
    public void Image_GaplessRetainsPreviousHandleWhileDecoding_AndTryGetNaturalSizeZeroGc()
    {
        var gate = new ManualResetEventSlim(initialState: false);
        var decoder = new GatedFakeImageDecoder(gate);
        using var cache = new ImageCacheManager(decoder);
        using var arena = new FrameArena();

        var srcA = ImageSource.FromBytes("gapless://a", new byte[] { 1, 2, 3, 4 });
        var srcB = ImageSource.FromBytes("gapless://b", new byte[] { 5, 6, 7, 8 });
        var srcC = ImageSource.FromBytes("gapless://c", new byte[] { 9, 10, 11, 12 });
        var srcFail = ImageSource.FromBytes("gapless://fail", new byte[] { 0 });

        var root = new GaplessImageHarnessComponent { Source = srcA, Gapless = true };
        var scene = new ComponentScene<GaplessImageHarnessComponent>(root);
        scene.AttachPlatformServices(textMetrics: null, clipboard: null, images: cache);
        ComponentHost host = scene.Host;
        ViewportMetrics vp = ViewportMetrics.FromLogical(320f, 200f, 1f);

        void RenderPass()
        {
            FrameBuilder b = arena.BeginFrame(vp.LogicalWidth, vp.LogicalHeight, vp.DpiScale);
            scene.Render(ref b, vp);
        }

        // 1. Decode srcA (allow gate immediately).
        gate.Set();
        RenderPass();
        SpinWait.SpinUntil(() => cache.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true), 2_000);
        RenderPass();
        ImageHandle handleA = arena.ActiveNodes[0].ImageHandle;
        Assert.True(handleA.IsValid);

        // Verify TryGetNaturalSize returns unscaled natural dimensions at 0 B GC.
        Assert.True(root.QueryNaturalSize(in srcA, out uint natW, out uint natH));
        Assert.Equal(640u, natW);
        Assert.Equal(480u, natH);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            _ = cache.TryGetNaturalSize(in srcA, out _, out _);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - allocBefore);

        // 2. Block decoder, switch to srcB: Gapless=true must keep handleA visible (zero blank flash).
        gate.Reset();
        root.Source = srcB;
        root.TriggerDirty();
        RenderPass();
        Assert.Equal(handleA, arena.ActiveNodes[0].ImageHandle);

        // 3. Rapid scrub srcB -> srcC while srcB is still blocked: still retains handleA!
        root.Source = srcC;
        root.TriggerDirty();
        RenderPass();
        Assert.Equal(handleA, arena.ActiveNodes[0].ImageHandle);

        // Unblock decoder: once srcC finishes, handle atomically flips to srcC's new handle.
        gate.Set();
        SpinWait.SpinUntil(() =>
        {
            cache.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
            return cache.TryLookupCurrent(in srcC, 512).Status == ImageLoadStatus.Ready;
        }, 2_000);
        RenderPass();
        ImageHandle handleC = arena.ActiveNodes[0].ImageHandle;
        Assert.True(handleC.IsValid);
        Assert.NotEqual(handleA, handleC);

        // 4. Switching to a failing source clears PreviousHandle so fallback/placeholder shows.
        root.Source = srcFail;
        root.TriggerDirty();
        RenderPass();
        SpinWait.SpinUntil(() =>
        {
            cache.DrainCompletionsOnUiThread(host, dispatchStatusEvents: true);
            return cache.TryLookupCurrent(in srcFail, 512).Status == ImageLoadStatus.Failed;
        }, 2_000);
        RenderPass();
        Assert.False(arena.ActiveNodes[0].ImageHandle.IsValid);

        // 5. With Gapless=false, switching from a ready source to a loading source clears handle immediately.
        root.Source = srcA;
        root.Gapless = false;
        root.TriggerDirty();
        RenderPass();
        Assert.Equal(handleA, arena.ActiveNodes[0].ImageHandle);

        gate.Reset();
        var srcD = ImageSource.FromBytes("gapless://d", new byte[] { 13, 14, 15, 16 });
        root.Source = srcD;
        root.TriggerDirty();
        RenderPass();
        Assert.False(arena.ActiveNodes[0].ImageHandle.IsValid);
        gate.Set();
    }

    private sealed class GaplessImageHarnessComponent : RaviaComponent
    {
        public ImageSource Source { get; set; } = ImageSource.None;
        public bool Gapless { get; set; }

        public void TriggerDirty() => StateHasChanged();

        public bool QueryNaturalSize(in ImageSource source, out uint width, out uint height) =>
            TryGetImageNaturalSize(in source, out width, out height);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style imgStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
            };
            ImageSource src = Source;
            _ = b.Image(
                in imgStyle,
                in src,
                componentId: selfId.Value,
                stableKey: 801u,
                gapless: Gapless);
        }
    }

    private sealed class GatedFakeImageDecoder(ManualResetEventSlim gate) : IImageDecoderBackend
    {
        private uint _nextId = 1;

        public bool TryDecodeOffThread(ReadOnlySpan<byte> encodedBytes, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            gate.Wait();
            if (encodedBytes.Length == 1 && encodedBytes[0] == 0)
            {
                decodedPtr = 0;
                metadata = default;
                return false;
            }

            decodedPtr = (nint)Interlocked.Increment(ref _nextId);
            metadata = new DecodedImageMetadata(640, 480, 320, 240);
            return true;
        }

        public bool TryDecodeOffThreadFit(ReadOnlySpan<byte> encodedBytes, uint targetWidthPx, uint targetHeightPx, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata) =>
            TryDecodeOffThread(encodedBytes, maxTargetPx, out decodedPtr, out metadata);

        public bool TryRasterizeSvgOffThread(ReadOnlySpan<byte> utf8Svg, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            decodedPtr = 0;
            metadata = default;
            return false;
        }

        public bool TryRasterizeSvgOffThreadFit(ReadOnlySpan<byte> utf8Svg, uint targetWidthPx, uint targetHeightPx, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            decodedPtr = 0;
            metadata = default;
            return false;
        }

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            handle = new ImageHandle((uint)decodedPtr, 1u);
            return true;
        }

        public void FreeDecoded(nint decodedPtr)
        {
        }

        public void ReleaseImage(ImageHandle handle)
        {
        }

        public int DrainEvictedImages(Span<ImageHandle> destination) => 0;
    }
}
