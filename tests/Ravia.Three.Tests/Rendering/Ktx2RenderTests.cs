using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Rendering;

/// <summary>
/// Plan m10c F3a-3 matrix rows 2, 5 and 7 (headless pixels): each precompressed format samples its colour like an
/// RGBA8 reference; a re-openable chain frees its CPU bytes after the upload and is re-opened after a purge; a changed
/// source fails closed; colour-space changes are state-only; an unsupported format or a mismatched native engine
/// samples the default; warm frames allocate 0 bytes.
/// </summary>
public sealed unsafe class Ktx2RenderTests
{
    private const byte R = 201, G = 65, B = 33;

    private static (Ktx2Tests.Store Store, KTX2Loader Loader) Loader(DocumentTests.Loop loop, WebGPURenderer renderer)
    {
        var store = new Ktx2Tests.Store();
        return (store, new KTX2Loader(store.Open, loop.Manager).DetectSupport(renderer));
    }

    private static void Settle(ThreeTestRig rig, DocumentTests.Loop loop, Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++)
        {
            loop.Wait(() => !loop.HasPendingPost);
            rig.Frame();
            Thread.Sleep(1);
        }

        Assert.True(done(), "Timed out waiting for the compressed texture.");
    }

    private static int Distance(byte[] a, byte[] b) =>
        System.Math.Max(System.Math.Abs(a[0] - b[0]), System.Math.Max(System.Math.Abs(a[1] - b[1]), System.Math.Abs(a[2] - b[2])));

    private static byte[] Reference(byte r, byte g, byte b, ColorSpace space)
    {
        using var rig = new ThreeTestRig(16, 16);
        var data = new DataTexture(new byte[] { r, g, b, 255 }, 1, 1) { ColorSpace = space, NeedsUpdate = true };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = data });
        rig.RenderWarm(scene, camera);
        return rig.Centre;
    }

    [MacOsGoldenTheory]
    [InlineData(Ktx2Fixture.Astc, 0)]
    [InlineData(Ktx2Fixture.AstcSrgb, 0)]
    [InlineData(Ktx2Fixture.Bc7, 0)]
    [InlineData(Ktx2Fixture.Bc7Srgb, 0)]
    [InlineData(Ktx2Fixture.Etc2, 2)]
    [InlineData(Ktx2Fixture.Etc2Srgb, 2)]
    [InlineData(Ktx2Fixture.Rgba8, 0)]
    [InlineData(Ktx2Fixture.Rgba8Srgb, 0)]
    public void EachFormatSamplesLikeTheRgba8Reference(uint vk, int etcBias)
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var (store, loader) = Loader(loop, rig.Renderer);
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(vk, 16, 16, 5, R, G, B).Bytes();
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Info.Memory.Textures);
        Assert.Equal(CompressedTextureFallback.None, texture.FallbackReason);

        byte Quantize(byte c) => etcBias == 0 ? c : (byte)System.Math.Min(255, ((c >> 4) * 17) + etcBias);
        byte[] expected = Reference(Quantize(R), Quantize(G), Quantize(B), texture.ColorSpace);
        Assert.True(Distance(expected, rig.Centre) <= 3, $"{string.Join(',', rig.Centre)} vs {string.Join(',', expected)}");
    }

    [MacOsGoldenFact]
    public void RecipeChainsFreeTheirBytesAndReopenAfterAPurge()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var (store, loader) = Loader(loop, rig.Renderer);
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, R, G, B).Bytes();
        long retained = AssetWorker.Retained.Used;
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        Assert.True(AssetWorker.Retained.Used > retained);
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        byte[] first = rig.Centre;
        Assert.Null(chain.Data);
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Equal(1, store.Opens);
        Assert.Equal(1, chain.Generation);

        rig.Renderer.PurgeTextures();
        Settle(rig, loop, () => rig.Renderer.Info.Memory.Textures == 1 && chain.Data is null);
        Assert.Equal(2, store.Opens);
        Assert.Equal(1, chain.Generation);
        Assert.True(rig.Renderer.Tracker.CompressedReopens >= 1);
        Assert.True(Distance(first, rig.Centre) <= 1);
        Assert.Equal(retained, AssetWorker.Retained.Used);

        // A source whose bytes changed fails closed: the default is sampled, nothing stays charged.
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, 9, 9, 9).Bytes();
        rig.Renderer.PurgeTextures();
        Settle(rig, loop, () => texture.FallbackReason == CompressedTextureFallback.ReopenFailed);
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);
        Assert.False(chain.RequestReopen(rig.Renderer));
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void CapsResultsFailClosedOrRetry()
    {
        using var rig = new ThreeTestRig(8, 8);
        WebGPURenderer renderer = rig.Renderer;
        renderer.ApplyAssetCaps(ThreeNativeStatus.InvalidArgument, 0xF, 1);
        Assert.Equal(WebGPURenderer.AssetCapsRgba8, renderer.AssetMask);
        renderer.ApplyAssetCaps(ThreeNativeStatus.Ok, 0x3, 2);
        Assert.Equal(0xBu, renderer.AssetMask);
        renderer.ApplyAssetCaps(ThreeNativeStatus.Unsupported, 0xF, 3);
        Assert.True(renderer.AssetCapsMismatch);
        Assert.Equal(WebGPURenderer.AssetCapsRgba8, renderer.AssetMask);
    }

    [MacOsGoldenFact]
    public void BudgetRefusalKeepsTheChainAndRetriesAfterRoomIsFreed()
    {
        long cap = TextureBudget.MaxBytes;
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var (store, loader) = Loader(loop, rig.Renderer);
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Bc7, 16, 16, 5, R, G, B).Bytes();
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        try
        {
            TextureBudget.MaxBytes = 1;
            rig.RenderWarm(scene, camera);
            rig.Frame();
            Assert.Equal(0, rig.Renderer.Info.Memory.Textures);
            Assert.NotNull(texture.Source.Compressed!.Data);
            TextureBudget.MaxBytes = cap;
            texture.NeedsUpdate = true;
            Settle(rig, loop, () => rig.Renderer.Info.Memory.Textures == 1);
            Assert.Null(texture.Source.Compressed.Data);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
        }
    }

    [MacOsGoldenFact]
    public void TwoRenderersShareOneRecipeWithoutReopenLoops()
    {
        using var loop = new DocumentTests.Loop();
        using var a = new ThreeTestRig(16, 16);
        using var b = new ThreeTestRig(16, 16);
        var (store, loader) = Loader(loop, a.Renderer);
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, R, G, B).Bytes();
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        (Scene sa, Camera ca, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        (Scene sb, Camera cb, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        a.RenderWarm(sa, ca);
        b.RenderWarm(sb, cb);
        Settle(b, loop, () => b.Renderer.Info.Memory.Textures == 1);
        int opens = store.Opens;
        for (int i = 0; i < 20; i++)
        {
            loop.Wait(() => !loop.HasPendingPost);
            a.Frame();
            b.Frame();
        }

        Assert.Equal(opens, store.Opens);
        Assert.Equal((1, 1), (a.Renderer.Info.Memory.Textures, b.Renderer.Info.Memory.Textures));
        Assert.Null(texture.Source.Compressed!.Data);
    }

    /// <summary>
    /// A renderer whose device cannot sample the file draws first in every turn: it must not take the bytes another
    /// renderer asked for, nor turn a failed source into one that is read again.
    /// </summary>
    [MacOsGoldenFact]
    public void AnIncapableRendererDoesNotMakeACapableOneReadAgain()
    {
        using var loop = new DocumentTests.Loop();
        using var a = new ThreeTestRig(16, 16);
        var b = new ThreeTestRig(16, 16);
        try
        {
            var (store, loader) = Loader(loop, b.Renderer);
            store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, R, G, B).Bytes();
            (Scene warm, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial());
            a.RenderWarm(warm, camera);
            a.Renderer.AssetMask = WebGPURenderer.AssetCapsRgba8;
            CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
            CompressedChain chain = texture.Source.Compressed!;
            (Scene scene, Camera view, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
            a.RenderWarm(scene, view);
            b.RenderWarm(scene, view);
            void Turns(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    loop.Wait(() => !loop.HasPendingPost && !chain.Reopening);
                    a.Frame();
                    b.Frame();
                }
            }

            Turns(40);
            Assert.InRange(store.Opens, 1, 2);
            Assert.Equal((0, 1), (a.Renderer.Info.Memory.Textures, b.Renderer.Info.Memory.Textures));
            Assert.Null(chain.Data);

            // A source that is gone stays failed, whoever draws.
            store.Files.Remove("a.ktx2");
            int opens = store.Opens;
            b.Renderer.PurgeTextures();
            Turns(20);
            Assert.Equal((opens + 1, CompressedTextureFallback.ReopenFailed), (store.Opens, texture.FallbackReason));

            // Bytes the capable renderer asked for before it went are freed by the one that is left.
            store.Files["b.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, R, G, B).Bytes();
            CompressedTexture last = Ktx2Tests.Load(loop, loader, "b.ktx2");
            chain = last.Source.Compressed!;
            ((MeshBasicMaterial)((Mesh)scene.Children[0]).Material).Map = last;
            Turns(4);
            b.Renderer.PurgeTextures();
            b.Frame();
            Assert.True(chain.Reopening);
            b.Dispose();
            loop.Wait(() => !loop.HasPendingPost && !chain.Reopening);
            Assert.NotNull(chain.Data);
            a.Frame();
            Assert.Null(chain.Data);
        }
        finally
        {
            b.Dispose();
        }
    }

    [MacOsGoldenFact]
    public void ColourSpaceChangesAreStateOnly()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var (store, loader) = Loader(loop, rig.Renderer);
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Bc7, 16, 16, 5, R, G, B).Bytes();
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        byte[] linear = rig.Centre;
        int textures = 0;
        ulong data = 1;
        rig.Renderer.TestBeforeSubmit = writer =>
        {
            textures = writer.TextureCount;
            if (textures > 0) data = writer.Textures[textures - 1].Data;
        };
        texture.ColorSpace = ColorSpace.SRGB;
        rig.Frame();
        Assert.Equal(1, textures);
        Assert.Equal(0UL, data);
        byte[] srgb = rig.Centre;
        Assert.True(Distance(linear, srgb) > 10, $"{string.Join(',', linear)} vs {string.Join(',', srgb)}");
        Assert.True(Distance(Reference(R, G, B, ColorSpace.SRGB), srgb) <= 3);
        Assert.Equal(1, texture.Source.Compressed!.Generation);
    }

    [MacOsGoldenFact]
    public void UnsupportedAndMismatchedEnginesSampleTheDefault()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var (store, loader) = Loader(loop, rig.Renderer);
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Etc2, 16, 16, 5, R, G, B).Bytes();
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        Assert.True(rig.Renderer.DeviceReady);
        uint mask = rig.Renderer.AssetMask;
        Assert.Equal(0xFu, mask & 0xF);
        Assert.Equal(mask & 0xF, loader.Mask);

        rig.Renderer.AssetMask = WebGPURenderer.AssetCapsRgba8;
        rig.Frame();
        Assert.Equal(CompressedTextureFallback.UnsupportedFormat, texture.FallbackReason);
        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);

        // A loader whose device lacks the format frees the bytes at once (the source is re-opened later).
        long retained = AssetWorker.Retained.Used;
        CompressedTexture dropped = Ktx2Tests.Load(loop, loader, "a.ktx2");
        Assert.Null(dropped.Source.Compressed!.Data);
        Assert.Equal(retained, AssetWorker.Retained.Used);

        rig.Renderer.AssetCapsMismatch = true;
        rig.Frame();
        Assert.Equal(CompressedTextureFallback.NativeMismatch, texture.FallbackReason);
        Assert.Equal(Ktx2Job.PreReady | Ktx2Job.AllFormats, loader.Mask);

        rig.Renderer.AssetCapsMismatch = false;
        rig.Renderer.AssetMask = mask;
        Settle(rig, loop, () => rig.Renderer.Info.Memory.Textures == 1);
        Assert.Equal(CompressedTextureFallback.None, texture.FallbackReason);
        Assert.Equal(1u << 2, ResourceTracker.CapabilityBit(ThreeAbi.TexEtc2Rgba8));
        Assert.Equal(WebGPURenderer.AssetCapsRgba8, ResourceTracker.CapabilityBit(ThreeAbi.TexRgba8Chain));
    }

    [MacOsGoldenFact]
    public void InvalidSamplerStateIsCountedOnceAndRecovers()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(16, 16);
        var (store, loader) = Loader(loop, rig.Renderer);
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 16, 16, 5, R, G, B).Bytes();
        CompressedTexture texture = Ktx2Tests.Load(loop, loader, "a.ktx2");
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(new MeshBasicMaterial { Map = texture });
        rig.RenderWarm(scene, camera);
        texture.WrapS = 12345;
        texture.NeedsUpdate = true;
        rig.Frame();
        rig.Frame();
        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);
        texture.WrapS = ThreeConstants.RepeatWrapping;
        texture.NeedsUpdate = true;
        Settle(rig, loop, () => rig.Renderer.Info.Memory.Textures == 1);
    }

    [MacOsGoldenFact]
    public void WarmFramesWithColourSpaceTogglesAllocateNothing()
    {
        using var loop = new DocumentTests.Loop();
        using var rig = new ThreeTestRig(32, 32);
        var (store, loader) = Loader(loop, rig.Renderer);
        uint[] formats = [Ktx2Fixture.Astc, Ktx2Fixture.Bc7, Ktx2Fixture.Etc2, Ktx2Fixture.Rgba8];
        var scene = new Scene();
        var camera = new OrthographicCamera(-4, 4, 1, -1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        camera.UpdateProjectionMatrix();
        var geometry = new PlaneGeometry(2, 2);
        var textures = new CompressedTexture[formats.Length];
        for (int i = 0; i < formats.Length; i++)
        {
            store.Files[$"{i}.ktx2"] = Ktx2Fixture.Solid(formats[i], 16, 16, 5, R, G, B).Bytes();
            textures[i] = Ktx2Tests.Load(loop, loader, $"{i}.ktx2");
        }

        // Plan m10c F3a-3 matrix row 7: 1,000 meshes, half of them clones sharing a cloned texture's chain.
        var clones = new Texture[formats.Length];
        for (int i = 0; i < formats.Length; i++) clones[i] = textures[i].Clone();
        for (int i = 0; i < 1000; i++)
        {
            int f = i % formats.Length;
            var mesh = new Mesh(geometry, new MeshBasicMaterial { Map = i < 500 ? textures[f] : clones[f] });
            mesh.Position.Set(-3 + (2 * f), 0, -(i % 50) * 0.01f);
            mesh.Scale.Set(0.5f, 0.5f, 1);
            scene.Add(i < 500 ? mesh : mesh.Clone());
        }

        var state = new Toggle(rig.Renderer, scene, camera, textures[0]);
        rig.Renderer.SetAnimationLoop(state, static (s, _) =>
        {
            if ((++s.Tick & 7) == 0)
                s.Texture.ColorSpace = s.Texture.ColorSpace == ColorSpace.SRGB ? ColorSpace.NoColorSpace : ColorSpace.SRGB;
            s.Renderer.Render(s.Scene, s.Camera);
        });
        _ = rig.Harness.Controller.StepIfDirty();
        for (int i = 0; i < 30; i++) rig.Frame();
        Assert.Equal(1000, scene.Children.Count);
        // Info counts GPU textures: each original and its clone share one.
        Assert.Equal(formats.Length, rig.Renderer.Info.Memory.Textures);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) rig.Frame();
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(formats.Length, rig.Renderer.Info.Memory.Textures);
    }

    private sealed class Toggle(WebGPURenderer renderer, Scene scene, Camera camera, Texture texture)
    {
        internal WebGPURenderer Renderer { get; } = renderer;
        internal Scene Scene { get; } = scene;
        internal Camera Camera { get; } = camera;
        internal Texture Texture { get; } = texture;
        internal int Tick { get; set; }
    }
}
