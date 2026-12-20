using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class GltfImageTests
{
    private sealed class Permit : IDisposable
    {
        internal Permit() => Assert.True(AssetWorker.Worker.Wait(0));
        public void Dispose() => AssetWorker.Worker.Release();
    }

    [Fact]
    public void InvalidInputReturnsBothReservations()
    {
        using var permit = new Permit();
        long live = DecodedImageHandle.LiveBytes;
        long transient = AssetWorker.Transient.Used;
        long assets = F3Admission.Assets.Used;
        var image = new GltfImageDecode(new byte[] { 255, 216, 255, 217 }, 0);
        var failure = Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], CancellationToken.None));
        Assert.Equal(3, failure.Status);
        Assert.Equal(live, DecodedImageHandle.LiveBytes);
        Assert.Equal(transient, AssetWorker.Transient.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);
    }

    [Fact]
    public void StaleStatusAndEqualAreaRecovery()
    {
        using var permit = new Permit();
        byte[] bytes = SceneTests.Fixture("gray.jpg");
        using var image = new GltfImageDecode(bytes, 7);
        Assert.Equal(4, image.Error(2).Status);
        Assert.Equal(4, image.InspectStatus(1));
        Assert.Equal(1, image.Error(1).Status);
        using var empty = new GltfImageDecode(default, 0);
        Assert.Equal(1, empty.InspectStatus(1));
        Assert.Contains("/images/7", image.Error(2).Message, StringComparison.Ordinal);
        long baseline = AssetWorker.Transient.Used;
        GltfImageDecode.Decode([image], CancellationToken.None);
        using (var original = image.Take())
        {
            Assert.Equal(baseline + GltfImageStorage.Granularity + 256, AssetWorker.Transient.Used);
            Assert.Equal(5, original.Width);
            Assert.Equal(3, original.Height);
        }

        // Simulate a corrupt origin. Swap SOF0 dimensions without changing
        // area, coefficient allocation, byte count or entropy coding.
        (bytes[77], bytes[79]) = (bytes[79], bytes[77]);
        Assert.Equal(3, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], default)).Status);
        Assert.Equal(baseline, AssetWorker.Transient.Used);
    }

    [Fact]
    public void ZeroPaddingWarningSurvivesRecovery()
    {
        using var loop = new DocumentTests.Loop();
        // Authored 1x1 grayscale, stored row 00 13 with one trailing IDAT zero.
        byte[] bytes = Convert.FromHexString("89504e470d0a1a0a0000000d49484452000000010000000108000000003a7e9b550000000e494441547801010200fdff00130015001400c598a07f0000000049454e44ae426082");
        using var image = new GltfImageDecode(bytes, 0);
        using (new Permit()) GltfImageDecode.Decode([image], default);
        Assert.Equal(16, image.Warnings);
        using var origin = new GltfImageOrigin(image, new MemoryStream(), loop.Manager);
        DecodeScheduler.FreeDecoded(origin.Source, true);
        DecodeScheduler.Request(origin.Source, null);
        loop.Wait(() => origin.Source.LoadState == TextureLoadState.Ready);
        Assert.Equal(16, image.Warnings);
        Assert.Equal(4, origin.Source.DecodedImage!.ByteCount);
        using var permit = new Permit();
        Assert.Equal(5, Assert.Throws<AssetFailure>(() => new AssetWorker(default)).Status);
        DecodeScheduler.FreeDecoded(origin.Source, true);
        using var retry = new AssetWorker(default);
        Assert.Equal(AssetWorker.Transient.Limit / 4, retry.Buffer.Length);
    }

    [Fact]
    public void StagedPixelsExcludeSecondFullMobileGrantAndRetryAfterRelease()
    {
        using var permit = new Permit();
        const long mobile = 32L << 20;
        const long staged = 8L << 20;
        long baseline = AssetWorker.Transient.Used;
        long padding = AssetWorker.Transient.Limit - baseline - mobile;
        AssetWorker.ReserveTransient(padding);
        try
        {
            AssetWorker.ReserveTransient(staged);
            try
            {
                Assert.Equal(5, Assert.Throws<AssetFailure>(() => AssetWorker.ReserveTransient(mobile)).Status);
                Assert.Equal(5, Assert.Throws<AssetFailure>(() => new AssetWorker(default)).Status);
                Assert.Equal(baseline + padding + staged, AssetWorker.Transient.Used);
            }
            finally
            {
                AssetWorker.ReleaseTransient(staged);
            }

            AssetWorker.ReserveTransient(mobile);
            AssetWorker.ReleaseTransient(mobile);
        }
        finally
        {
            AssetWorker.ReleaseTransient(padding);
        }

        Assert.Equal(baseline, AssetWorker.Transient.Used);
        using var retry = new AssetWorker(default);
        Assert.Equal(AssetWorker.Transient.Limit / 4, retry.Buffer.Length);
    }

    private sealed class Blocked(Task gate) : IImageFetcher
    {
        public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            byte[] png = SceneTests.Fixture("transparent.png");
            var buffer = new UnmanagedByteBuffer(png.Length);
            _ = buffer.TryAppend(png, maxBytes);
            return buffer;
        }
    }

    [Fact]
    public void ActiveOrdinaryDecodeRejectsBatchWithoutSelfWait()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var texture = new TextureLoader(new Blocked(gate.Task)).Load("https://example.invalid/blocked.png");
        using var image = new GltfImageDecode(SceneTests.Fixture("transparent.png"), 0);
        using var permit = new Permit();
        try
        {
            Assert.Equal(1, DecodeScheduler.InFlight);
            Assert.Equal(5, Assert.Throws<AssetFailure>(() => GltfImageDecode.Decode([image], default)).Status);
        }
        finally
        {
            gate.SetResult();
            Assert.True(SpinWait.SpinUntil(() =>
            {
                DecodeScheduler.DrainCompletions();
                return DecodeScheduler.IsIdle;
            }, TimeSpan.FromSeconds(5)));
            texture.Dispose();
            DecodeScheduler.FreeDecoded(texture.Source, true);
        }

        GltfImageDecode.Decode([image], default);
        using var decoded = image.Take();
        Assert.Equal(16, decoded.ByteCount);
    }
}
