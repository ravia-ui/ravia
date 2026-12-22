using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-3 step 3b (managed half): Basis Universal files (ETC1S, UASTC raw and Zstd) transcode for the loader's
/// mask (RGBA8 before the device is ready), are marked as transcoded so the renderer can retarget them once, keep the
/// precompressed path unchanged, and fail closed with stable codes and every reservation returned.
/// </summary>
public sealed class Ktx2BasisTests
{
    private static Ktx2Result Run(byte[] file, uint mask)
    {
        using var worker = new AssetWorker(CancellationToken.None);
        file.CopyTo(worker.Buffer.GetSpan());
        return Ktx2Job.Run(worker, file.Length, mask);
    }

    [Theory]
    [InlineData(1u, ThreeAbi.TexAstc4x4)]
    [InlineData(2u, ThreeAbi.TexBc7)]
    [InlineData(4u, ThreeAbi.TexEtc2Rgba8)]
    [InlineData(8u, ThreeAbi.TexRgba8Chain)]
    [InlineData(Ktx2Job.PreReady | Ktx2Job.AllFormats, ThreeAbi.TexRgba8Chain)]
    public void UastcTranscodesToTheFirstFormatOfTheMask(uint mask, uint format)
    {
        long retained = AssetWorker.Retained.Used;
        foreach (int scheme in new[] { 0, 2 })
        {
            Ktx2Result result = Run(BasisFixture.Uastc(16, 16, 5, scheme, 201, 65, 33), Ktx2Job.AnyPrecompressed | mask);
            Assert.Equal((format, 16, 16, 5, true, true), (result.Format, result.Width, result.Height, result.Levels, result.Srgb, result.Transcoded));
            int expected = format == ThreeAbi.TexRgba8Chain ? 4 * (256 + 64 + 16 + 4 + 1) : 16 * (16 + 4 + 1 + 1 + 1);
            Assert.Equal(expected, result.Chain.Length);
            if (format == ThreeAbi.TexRgba8Chain) Assert.Equal(new byte[] { 201, 65, 33, 255 }, result.Chain.Span[..4].ToArray());
            CompressedChain chain = result.ToChain(null);
            Assert.True(chain.Transcoded);
            Assert.False(chain.UpgradePending, "Without an origin there is nothing to re-transcode.");
            chain.Drop();
        }

        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void Etc1sTranscodesAndOneLevelRgba8GeneratesItsMipmaps()
    {
        long retained = AssetWorker.Retained.Used;
        byte[] etc1s = BasisFixture.Etc1s();
        Ktx2Result astc = Run(etc1s, Ktx2Job.AnyPrecompressed | 1);
        Assert.Equal((ThreeAbi.TexAstc4x4, 768, 512, 1, 192 * 128 * 16), (astc.Format, astc.Width, astc.Height, astc.Levels, astc.Chain.Length));
        Ktx2Result rgba = Run(etc1s, Ktx2Job.PreReady | Ktx2Job.AllFormats);
        Assert.Equal((ThreeAbi.TexRgba8, 0, 768 * 512 * 4), (rgba.Format, rgba.Levels, rgba.Chain.Length));
        Assert.Equal(astc.Hash, rgba.Hash);
        astc.Discard();
        rgba.Discard();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void PrecompressedFilesStillValidateForEveryFormat()
    {
        byte[] astc = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 4, 9, 9, 9).Bytes();
        Assert.Equal(4, Assert.Throws<AssetFailure>(() => Run(astc, 8)).Status);
        Ktx2Result result = Run(astc, Ktx2Job.AnyPrecompressed | 8);
        Assert.Equal((ThreeAbi.TexAstc4x4, false), (result.Format, result.Transcoded));
        result.Discard();
    }

    [Fact]
    public void LoaderTranscodesBeforeTheDeviceIsReadyAndInvalidFilesFailClosed()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        store.Files["uastc.ktx2"] = BasisFixture.Uastc(16, 8, 5, 2, 10, 200, 90, srgb: false);
        store.Files["etc1s.ktx2"] = BasisFixture.Etc1s();
        store.Files["array.ktx2"] = BasisFixture.Uastc(16, 16, 1, 0, 1, 2, 3, layers: 2);
        byte[] shortLevel = BasisFixture.Uastc(16, 16, 1, 0, 1, 2, 3);
        shortLevel[80 + 16] = 32;
        store.Files["short.ktx2"] = shortLevel;
        var model = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 1, 9, 9, 9);
        model.VkFormat = 0;
        store.Files["model.ktx2"] = model.Bytes();
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        var loader = new KTX2Loader(store.Open, loop.Manager);

        CompressedTexture uastc = Ktx2Tests.Load(loop, loader, "uastc.ktx2");
        CompressedChain chain = uastc.Source.Compressed!;
        Assert.Equal((CompressedTextureFormat.Rgba8, 5, ColorSpace.NoColorSpace), (uastc.CompressedFormat, uastc.LevelCount, uastc.ColorSpace));
        Assert.True(chain.Transcoded && chain.UpgradePending && uastc.IsUpgrading);
        Assert.Equal(new byte[] { 10, 200, 90, 255 }, chain.Data!.Span[..4].ToArray());
        uastc.Dispose();
        chain.Drop();

        CompressedTexture etc1s = Ktx2Tests.Load(loop, loader, "etc1s.ktx2");
        Assert.Equal((CompressedTextureFormat.Rgba8, 10, ColorSpace.SRGB), (etc1s.CompressedFormat, etc1s.LevelCount, etc1s.ColorSpace));
        etc1s.Dispose();
        etc1s.Source.Compressed!.Drop();

        Assert.Equal(("Unsupported", "/layerCount"), Code(Ktx2Tests.Fails(loop, loader, "array.ktx2")));
        Assert.Equal("Malformed", Ktx2Tests.Fails(loop, loader, "short.ktx2").Code);
        Assert.Equal(("Unsupported", "/dfd/basic"), Code(Ktx2Tests.Fails(loop, loader, "model.ktx2")));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);

        static (string, string) Code(Ktx2LoadException e) => (e.Code, e.Pointer);
    }

    [Fact]
    public void ChainsRetargetOnceAndKeepTheirFormatWhenARetargetFails()
    {
        using var renderer = new WebGPURenderer();
        var origin = new CountingOrigin();
        var chain = new CompressedChain(ThreeAbi.TexRgba8Chain, true, 16, 16, 5, origin) { Transcoded = true, UpgradePending = true };
        chain.RequestUpgrade(renderer, 8, ThreeAbi.TexRgba8Chain);
        Assert.Equal((0, false, false), (origin.Retargets, chain.UpgradePending, chain.Retargeting));

        chain.UpgradePending = true;
        chain.RequestUpgrade(renderer, 1, ThreeAbi.TexAstc4x4);
        chain.RequestUpgrade(renderer, 1, ThreeAbi.TexAstc4x4);
        Assert.Equal((1, true), (origin.Retargets, chain.Retargeting));
        int generation = chain.Generation;
        chain.Retarget(ThreeAbi.TexAstc4x4, 5, new ChainBytes(352), 0);
        Assert.Equal((ThreeAbi.TexAstc4x4, 5, generation + 1, false), (chain.Format, chain.Levels, chain.Generation, chain.Retargeting));
        Assert.Equal(352, chain.Data!.Length);

        // An origin without a re-transcode keeps the format.
        var plain = new CompressedChain(ThreeAbi.TexRgba8Chain, true, 16, 16, 5, new PlainOrigin()) { Transcoded = true, UpgradePending = true };
        plain.RequestUpgrade(renderer, 2, ThreeAbi.TexBc7);
        Assert.Equal((ThreeAbi.TexRgba8Chain, false, false), (plain.Format, plain.Retargeting, plain.UpgradePending));

        // A re-open that lost the race to a retarget asks again.
        Assert.True(plain.RequestReopen(null));
        Assert.True(plain.Reopening);
        plain.Stale();
        Assert.False(plain.Reopening);
        Assert.Equal(ThreeAbi.TexBc7, ResourceTracker.BasisTarget(6, plain));
        Assert.Equal(ThreeAbi.TexRgba8Chain, ResourceTracker.BasisTarget(8, plain));
        var odd = new CompressedChain(ThreeAbi.TexRgba8Chain, true, 6, 8, 4, null);
        Assert.Equal(ThreeAbi.TexRgba8Chain, ResourceTracker.BasisTarget(1, odd));
        Assert.Equal(ThreeAbi.TexEtc2Rgba8, ResourceTracker.BasisTarget(4, chain));
    }

    private sealed class CountingOrigin : CompressedOrigin
    {
        internal int Retargets;

        internal override void Reopen(CompressedChain chain) { }

        internal override void Retarget(CompressedChain chain, uint mask) => Retargets++;
    }

    private sealed class PlainOrigin : CompressedOrigin
    {
        internal override void Reopen(CompressedChain chain) { }
    }
}
