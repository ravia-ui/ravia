using System.Text;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-3 step 3b review fixes: the managed format choice is pinned to native's, a commit never frees bytes
/// newer than the upload it commits, a closed chain returns late deliveries' charges at once, glTF Basis images
/// re-read from their document (upgrade, re-open, close), and a full retained partition fails a load with Limit.
/// </summary>
public sealed class Ktx2BasisLifetimeTests
{
    private static Ktx2Result Run(byte[] file, uint mask)
    {
        using var worker = new AssetWorker(CancellationToken.None);
        file.CopyTo(worker.Buffer.GetSpan());
        return Ktx2Job.Run(worker, file.Length, mask);
    }

    [Fact]
    public void ManagedTargetChoiceMatchesNativeForEveryMask()
    {
        byte[][] files =
        [
            BasisFixture.Uastc(16, 16, 5, 2, 1, 2, 3),
            BasisFixture.Uastc(16, 16, 1, 0, 1, 2, 3),
            BasisFixture.Uastc(10, 8, 1, 0, 1, 2, 3),
            BasisFixture.Etc1s(),
        ];
        uint[] masks = [1, 2, 3, 4, 6, 8, 15, Ktx2Job.PreReady | Ktx2Job.AllFormats];
        foreach (byte[] file in files)
        {
            foreach (uint mask in masks)
            {
                Ktx2Result result = Run(file, Ktx2Job.AnyPrecompressed | mask);
                CompressedChain chain = result.ToChain(null);
                Assert.Equal(result.Format, ResourceTracker.BasisTarget(mask, chain));
                chain.Drop();
            }
        }
    }

    [Fact]
    public void ACommitFreesOnlyTheGenerationItUploaded()
    {
        long retained = AssetWorker.Retained.Used;
        var chain = new CompressedChain(ThreeAbi.TexRgba8Chain, true, 16, 16, 5, new NullOrigin()) { Transcoded = true };
        GltfResourceSet.Acquire(64);
        chain.Supply(new ChainBytes(64), 64);
        int staged = chain.Generation;
        GltfResourceSet.Acquire(32);
        chain.Retarget(ThreeAbi.TexAstc4x4, 5, new ChainBytes(32), 32);
        chain.Uploaded(staged);
        Assert.Equal((32, 32L), (chain.Data!.Length, chain.Charged));
        chain.Uploaded(chain.Generation);
        Assert.Null(chain.Data);
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void AClosedChainReturnsLateDeliveriesAtOnce()
    {
        long retained = AssetWorker.Retained.Used;
        var origin = new NullOrigin();
        var chain = new CompressedChain(ThreeAbi.TexRgba8Chain, true, 16, 16, 5, origin) { Transcoded = true, UpgradePending = true };
        GltfResourceSet.Acquire(64);
        chain.Supply(new ChainBytes(64), 64);
        using var renderer = new WebGPURenderer();
        chain.RequestUpgrade(renderer, 1, ThreeAbi.TexAstc4x4);
        Assert.True(chain.Retargeting);
        chain.Close();
        Assert.Equal((0L, retained), (chain.Charged, AssetWorker.Retained.Used));

        GltfResourceSet.Acquire(32);
        chain.Retarget(ThreeAbi.TexAstc4x4, 5, new ChainBytes(32), 32);
        GltfResourceSet.Acquire(16);
        chain.Supply(new ChainBytes(16), 16);
        Assert.Equal((0L, retained, false, ThreeAbi.TexRgba8Chain), (chain.Charged, AssetWorker.Retained.Used, chain.Retargeting, chain.Format));
        Assert.Null(chain.Data);
        Assert.False(chain.RequestReopen(null));
        chain.UpgradePending = true;
        chain.RequestUpgrade(renderer, 2, ThreeAbi.TexBc7);
        Assert.False(chain.Retargeting);
    }

    [Fact]
    public void GltfBasisImagesUpgradeReopenAndCloseFromTheirSource()
    {
        using var loop = new DocumentTests.Loop();
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        var store = new Ktx2Tests.Store();
        store.Files["models/m.gltf"] = Encoding.UTF8.GetBytes(Json);
        store.Files["models/albedo.ktx2"] = BasisFixture.Uastc(8, 8, 4, 2, 201, 65, 33);
        var gltf = new GLTFLoader(store.Open, loop.Manager);
        gltf.SetKTX2Loader(new KTX2Loader(store.Open, loop.Manager));
        GltfAsset asset = Await(loop, gltf.LoadAsync("asset://Demo/models/m.gltf"));
        var map = Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map);
        CompressedChain chain = map.Source.Compressed!;
        Assert.True(chain.UpgradePending && chain.Origin is GltfKtx2Recipe);
        Assert.Equal((ThreeAbi.TexRgba8Chain, 4 * (64 + 16 + 4 + 1)), (chain.Format, chain.Data!.Length));

        using var renderer = new WebGPURenderer();
        chain.RequestUpgrade(renderer, 1, ThreeAbi.TexAstc4x4);
        loop.Wait(() => !chain.Retargeting);
        Assert.Equal((ThreeAbi.TexAstc4x4, 16 * (4 + 1 + 1 + 1)), (chain.Format, chain.Data!.Length));

        // Uploaded: the bytes go; a purge re-reads the sidecar (recipe) in the same format.
        chain.Uploaded(chain.Generation);
        Assert.Equal((0L, (ChainBytes?)null), (chain.Charged, chain.Data));
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening);
        Assert.Equal((ThreeAbi.TexAstc4x4, 112, CompressedTextureFallback.None), (chain.Format, chain.Data!.Length, chain.Fallback));

        // A retarget still in flight when the asset goes returns its charge on delivery.
        chain.UpgradePending = true;
        chain.RequestUpgrade(renderer, 2, ThreeAbi.TexBc7);
        asset.Dispose();
        loop.Wait(() => !chain.Retargeting && !loop.HasPendingPost);
        Assert.Equal((0L, (ChainBytes?)null), (chain.Charged, chain.Data));
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);
    }

    [Fact]
    public void AFullRetainedPartitionFailsALoadWithLimit()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        store.Files["a.ktx2"] = BasisFixture.Uastc(64, 64, 7, 2, 1, 2, 3);
        var loader = new KTX2Loader(store.Open, loop.Manager);
        long retained = AssetWorker.Retained.Used;
        long fill = AssetWorker.Retained.Limit - retained - 1024;
        Assert.True(AssetWorker.Retained.TryReserve(fill));
        try
        {
            Assert.Equal("Limit", Ktx2Tests.Fails(loop, loader, "a.ktx2").Code);
        }
        finally
        {
            AssetWorker.Retained.Release(fill);
        }

        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void ReopenAndRetargetFailuresStaleDeliveriesAndRejectedPostsReturnEveryCharge()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        store.Files["astc.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 4, 9, 9, 9).Bytes();
        store.Files["basis.ktx2"] = BasisFixture.Uastc(16, 16, 5, 2, 1, 2, 3);
        var loader = new KTX2Loader(store.Open, loop.Manager);
        long retained = AssetWorker.Retained.Used;
        using var renderer = new WebGPURenderer();

        // A missing source: the re-open fails closed.
        CompressedTexture astc = Ktx2Tests.Load(loop, loader, "astc.ktx2");
        CompressedChain a = astc.Source.Compressed!;
        a.Uploaded(a.Generation);
        store.Files.Remove("astc.ktx2");
        Assert.True(a.RequestReopen(null));
        loop.Wait(() => !a.Reopening && !loop.HasPendingPost);
        Assert.Equal(CompressedTextureFallback.ReopenFailed, a.Fallback);

        // A re-open that a retarget overtook delivers the old format: it is returned and asked again.
        CompressedTexture basis = Ktx2Tests.Load(loop, loader, "basis.ktx2");
        CompressedChain b = basis.Source.Compressed!;
        b.Uploaded(b.Generation);
        Assert.True(b.RequestReopen(null));
        GltfResourceSet.Acquire(352);
        b.Retarget(ThreeAbi.TexAstc4x4, 5, new ChainBytes(352), 352);
        loop.Wait(() => !b.Reopening && !loop.HasPendingPost);
        Assert.Equal((ThreeAbi.TexAstc4x4, CompressedTextureFallback.None, 352L), (b.Format, b.Fallback, b.Charged));
        b.Uploaded(b.Generation);

        // The owner no longer accepts posts: both a re-open and a retarget return what they read.
        loop.RejectPosts = true;
        Assert.True(b.RequestReopen(null));
        SpinWait.SpinUntil(() => !b.Reopening, 5000);
        Assert.Equal(CompressedTextureFallback.ReopenFailed, b.Fallback);
        b.UpgradePending = true;
        b.RequestUpgrade(renderer, 2, ThreeAbi.TexBc7);
        SpinWait.SpinUntil(() => !b.Retargeting, 5000);
        Assert.Equal((ThreeAbi.TexAstc4x4, false), (b.Format, b.Retargeting));
        loop.RejectPosts = false;
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    /// <summary>A re-open that a retarget overtook is obsolete: its failure does not end the chain's recovery.</summary>
    [Fact]
    public void AnObsoleteReopenThatFailsIsStaleNotFailed()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        byte[] file = BasisFixture.Uastc(16, 16, 5, 2, 1, 2, 3);
        store.Files["basis.ktx2"] = file;
        CompressedTexture basis = Ktx2Tests.Load(loop, new KTX2Loader(store.Open, loop.Manager), "basis.ktx2");
        CompressedChain chain = basis.Source.Compressed!;
        chain.Uploaded(chain.Generation);
        store.Files.Remove("basis.ktx2");
        Assert.True(chain.RequestReopen(null));
        GltfResourceSet.Acquire(352);
        chain.Retarget(ThreeAbi.TexAstc4x4, 5, new ChainBytes(352), 352);
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal(CompressedTextureFallback.None, chain.Fallback);

        // Uploaded, then purged: the chain comes back in the new format.
        chain.Uploaded(chain.Generation);
        store.Files["basis.ktx2"] = file;
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal((ThreeAbi.TexAstc4x4, CompressedTextureFallback.None, 368L), (chain.Format, chain.Fallback, chain.Charged));
        chain.Drop();
    }

    /// <summary>The same for an obsolete re-open whose delivery the owner no longer accepts: the newer chain can come back.</summary>
    [Fact]
    public void AnObsoleteReopenThatIsAbandonedDoesNotFailTheNewerChain()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        store.Files["basis.ktx2"] = BasisFixture.Uastc(16, 16, 5, 2, 1, 2, 3);
        long retained = AssetWorker.Retained.Used;
        CompressedTexture basis = Ktx2Tests.Load(loop, new KTX2Loader(store.Open, loop.Manager), "basis.ktx2");
        CompressedChain chain = basis.Source.Compressed!;
        chain.Uploaded(chain.Generation);
        AssetWorker.Worker.Wait();
        try
        {
            Assert.True(chain.RequestReopen(null));
            GltfResourceSet.Acquire(352);
            chain.Retarget(ThreeAbi.TexAstc4x4, 5, new ChainBytes(352), 352);
            loop.RejectPosts = true;
        }
        finally
        {
            AssetWorker.Worker.Release();
        }

        Assert.True(SpinWait.SpinUntil(() => !chain.Reopening, 5000));
        loop.RejectPosts = false;
        Assert.Equal((CompressedTextureFallback.None, 352L), (chain.Fallback, chain.Charged));
        chain.Uploaded(chain.Generation);
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal((ThreeAbi.TexAstc4x4, CompressedTextureFallback.None, 368L), (chain.Format, chain.Fallback, chain.Charged));
        chain.Drop();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    private static GltfAsset Await(DocumentTests.Loop loop, Task<GltfAsset> task)
    {
        loop.Wait(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private const string Json = """
        {"asset":{"version":"2.0"},"extensionsUsed":["KHR_texture_basisu"],"extensionsRequired":["KHR_texture_basisu"],
         "images":[{"uri":"albedo.ktx2","mimeType":"image/ktx2"}],
         "textures":[{"extensions":{"KHR_texture_basisu":{"source":0}}}],
         "materials":[{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}]}
        """;

    private sealed class NullOrigin : CompressedOrigin
    {
        internal override void Reopen(CompressedChain chain) { }

        internal override void Retarget(CompressedChain chain, uint mask) { }
    }
}
