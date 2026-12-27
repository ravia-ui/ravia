using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

public sealed class MaterialTests
{
    [Fact]
    public void LastRootReleaseDrainsBothRenderersIndependently()
    {
        long live = DecodedImageHandle.LiveBytes;
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        using var copy = asset.Scene.Clone();
        var color = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!;
        var source = color.Source;
        using var a = new WebGPURenderer();
        using var b = new WebGPURenderer();
        using var writer = new DrawListWriter();
        void Submit(ResourceTracker tracker, bool defer)
        {
            writer.Reset();
            tracker.BeginFrame(writer);
            if (defer) tracker.PrepareTexture(color, writer);
            tracker.Commit(defer ? new RaviaThreeInfo { Flags = ThreeAbi.InfoUploadsDeferred } : default);
            writer.ReleasePins();
        }

        Submit(a.Tracker, true);
        Submit(b.Tracker, true);
        Assert.Equal(2, source.ImportedClaims);
        asset.Dispose();
        Assert.False(color.IsDisposed);
        copy.Dispose();
        Assert.True(color.IsDisposed);
        Submit(b.Tracker, false);
        Assert.Equal(1, source.ImportedClaims);
        Assert.NotNull(source.DecodedImage);
        Submit(a.Tracker, false);
        Assert.Equal(0, source.ImportedClaims);
        Assert.Null(source.DecodedImage);
        Assert.Equal(live, DecodedImageHandle.LiveBytes);
        Assert.Equal(0, a.Tracker.LiveTextureSlots);
        Assert.Equal(0, b.Tracker.LiveTextureSlots);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedViewsWakeOnceEvenWhenFirstViewIsReleased(bool releaseFirst)
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        using var renderer = new WebGPURenderer();
        var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
        var color = material.Map!;
        var data = material.MetalnessMap!;
        var source = color.Source;
        int wakes = 0;
        renderer.TextureReady += _ => wakes++;
        DecodeScheduler.FreeDecoded(source, true);
        DecodeScheduler.Request(source, renderer, renderer.Tracker.GetTextureSlot(color).ImportedWaiter);
        DecodeScheduler.Request(source, renderer, renderer.Tracker.GetTextureSlot(data).ImportedWaiter);
        if (releaseFirst) color.Dispose();
        loop.Wait(() => source.LoadState == TextureLoadState.Ready);
        Assert.Equal(1, wakes);
    }

    [Fact]
    public void StaleGenerationDropsRecoveredPixelsBeforePublication()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        var source = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;
        DecodeScheduler.FreeDecoded(source, true);
        long baseline = AssetWorker.Transient.Used;
        DecodeScheduler.Request(source, null);
        Assert.True(SpinWait.SpinUntil(() => loop.HasPendingPost, TimeSpan.FromSeconds(5)));
        Assert.True(AssetWorker.Transient.Used > baseline);
        RaviaHotReloadRegistry.NotifyHotReload(null);
        loop.Wait(() => source.LoadState == TextureLoadState.Failed);
        Assert.Null(source.DecodedImage);
        Assert.Equal(baseline, AssetWorker.Transient.Used);
    }

    [Fact]
    public void DeferredViewsSurviveAbandonedRestageAndIndependentRelease()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
        var color = material.Map!;
        var data = material.MetalnessMap!;
        var source = color.Source;
        var image = source.DecodedImage;
        Assert.NotNull(image);
        using var writer = new DrawListWriter();
        var tracker = new ResourceTracker();
        try
        {
            for (int i = 0; i < 2; i++)
            {
                writer.Reset();
                tracker.BeginFrame(writer);
                tracker.PrepareTexture(color, writer);
                tracker.PrepareTexture(data, writer);
                if (i == 0) tracker.Commit(new RaviaThreeInfo { Flags = ThreeAbi.InfoUploadsDeferred });
                else tracker.Abandon(requeueReleases: true);
                writer.ReleasePins();
                Assert.Same(image, source.DecodedImage);
                Assert.Equal(2, source.ImportedClaims);
            }

            color.Dispose();
            writer.Reset();
            tracker.BeginFrame(writer);
            tracker.Commit(default);
            Assert.Equal(1, source.ImportedClaims);
            Assert.Same(image, source.DecodedImage);
            writer.Reset();
            tracker.BeginFrame(writer);
            tracker.PrepareTexture(data, writer);
            tracker.Commit(default);
            writer.ReleasePins();
            Assert.Equal(0, source.ImportedClaims);
            Assert.Null(source.DecodedImage);
            Assert.True(image.IsClosed);
        }
        finally
        {
            tracker.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RetryAfterPressureOrDispatchRejectionWakesTheOriginalRenderer(bool reject)
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        using var renderer = new WebGPURenderer();
        var source = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;
        DecodeScheduler.FreeDecoded(source, true);
        int redraws = 0;
        renderer.RedrawRequested += _ => redraws++;
        long cap = DecodeScheduler.PendingBytesCap;
        try
        {
            if (reject) loop.RejectPosts = true;
            else DecodeScheduler.PendingBytesCap = 0;
            DecodeScheduler.Request(source, renderer);
            loop.Wait(() => source.LoadState == TextureLoadState.Failed);
        }
        finally
        {
            loop.RejectPosts = false;
            DecodeScheduler.PendingBytesCap = cap;
        }

        Assert.True(DecodeScheduler.RetryFailed() > 0);
        Assert.Equal(1, redraws);
        Assert.Equal(TextureLoadState.Unloaded, source.LoadState);
        DecodeScheduler.Request(source, renderer);
        loop.Wait(() => source.LoadState == TextureLoadState.Ready);
        Assert.NotNull(source.DecodedImage);
    }

    [Fact]
    public void PhysicalMapsRespectTransformChannelsAndNativeDropOrder()
    {
        using var loop = new DocumentTests.Loop();
        string image = Convert.ToBase64String(SceneTests.Fixture("transparent.png"));
        string json = """
            {"asset":{"version":"2.0"},"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],
             "images":[{"uri":"data:image/png;base64,IMAGE"}],"textures":[{"source":0}],
             "accessors":[{"type":"VEC3","componentType":5126,"count":3,"min":[0,0,0],"max":[0,0,0]},
                          {"type":"VEC2","componentType":5126,"count":3}],
             "meshes":[{"primitives":[
               {"material":0,"attributes":{"POSITION":0,"TEXCOORD_0":1,"TEXCOORD_1":1}},
               {"material":0,"attributes":{"POSITION":0,"TEXCOORD_1":1}},
               {"material":0,"attributes":{"POSITION":0,"TEXCOORD_0":1,"TEXCOORD_2":1}}]}],
             "materials":[{"pbrMetallicRoughness":{"baseColorTexture":{"index":0,
                "extensions":{"KHR_texture_transform":{"texCoord":1}}},"metallicRoughnessTexture":{"index":0}},
               "normalTexture":{"index":0,"scale":0.5},"occlusionTexture":{"index":0},"emissiveTexture":{"index":0},
               "extensions":{"KHR_materials_clearcoat":{"clearcoatFactor":0.5,"clearcoatTexture":{"index":0},
                 "clearcoatNormalTexture":{"index":0,"scale":0.25},"clearcoatRoughnessTexture":{"index":0}},
                 "KHR_materials_sheen":{"sheenColorTexture":{"index":0},"sheenRoughnessTexture":{"index":0}},
                 "KHR_materials_specular":{"specularTexture":{"index":0},"specularColorTexture":{"index":0}},
                 "KHR_materials_transmission":{"transmissionFactor":0.5,"transmissionTexture":{"index":0}},
                 "KHR_materials_volume":{"thicknessFactor":0.25,"thicknessTexture":{"index":0}}}}]}
            """.Replace("IMAGE", image, StringComparison.Ordinal);
        using var asset = SceneTests.LoadBytes(loop, "physical.gltf", System.Text.Encoding.UTF8.GetBytes(json));
        var meshes = asset.Scene.Children[0].Children;
        var source = Assert.IsType<MeshPhysicalMaterial>(asset.Materials[0]);
        Assert.Equal(1, source.Map!.Channel);
        Assert.NotNull(source.SheenColorMap);

        // r186 changes the sign of y when it derives the tangents, because v points down in glTF.
        Assert.Equal((0.5f, -0.5f), (source.NormalScale.X, source.NormalScale.Y));
        Assert.Equal((0.25f, -0.25f), (source.ClearcoatNormalScale.X, source.ClearcoatNormalScale.Y));
        var full = Assert.IsType<MeshPhysicalMaterial>(Assert.IsAssignableFrom<Mesh>(meshes[0]).Material);
        Assert.Same(source.Map, full.Map);
        Assert.NotNull(full.SpecularColorMap);
        Assert.Null(full.SheenColorMap);
        Assert.Null(full.SheenRoughnessMap);
        var one = Assert.IsType<MeshPhysicalMaterial>(Assert.IsAssignableFrom<Mesh>(meshes[1]).Material);
        Assert.Same(source.Map, one.Map);
        Assert.Null(one.ClearcoatNormalMap);
        Assert.Null(one.SpecularIntensityMap);
        Assert.Null(one.MetalnessMap);
        var zero = Assert.IsType<MeshPhysicalMaterial>(Assert.IsAssignableFrom<Mesh>(meshes[2]).Material);
        Assert.Null(zero.Map);
        Assert.NotNull(zero.SheenColorMap);

        // The copies for the map limit and for missing texture coordinates are what is drawn. They keep both signs.
        Assert.NotSame(source, full);
        Assert.NotSame(source, zero);
        foreach (MeshPhysicalMaterial drawn in new[] { full, zero })
        {
            Assert.NotNull(drawn.NormalMap);
            Assert.NotNull(drawn.ClearcoatNormalMap);
            Assert.Equal((0.5f, -0.5f), (drawn.NormalScale.X, drawn.NormalScale.Y));
            Assert.Equal((0.25f, -0.25f), (drawn.ClearcoatNormalScale.X, drawn.ClearcoatNormalScale.Y));
        }

        Assert.Contains(asset.Warnings, w => w.Contains("clearcoatNormalTexture uses derivative", StringComparison.Ordinal));
        Assert.Contains(asset.Warnings, w => w.Contains("sheenColorTexture skipped at the 11-map", StringComparison.Ordinal));
        Assert.Contains(asset.Warnings, w => w.Contains("primitive 2: baseColorTexture skipped", StringComparison.Ordinal));
    }

    [Fact]
    public void ColorAndDataViewsShareBytesAndRemapLightTarget()
    {
        long live = DecodedImageHandle.LiveBytes;
        long transient = AssetWorker.Transient.Used;
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        var m = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
        Assert.NotNull(m.Map);
        Assert.NotNull(m.MetalnessMap);
        Assert.NotSame(m.Map, m.MetalnessMap);
        Assert.Same(m.Map.Source, m.MetalnessMap.Source);
        Assert.Equal(ColorSpace.SRGB, m.Map.ColorSpace);
        Assert.Equal(ColorSpace.NoColorSpace, m.MetalnessMap.ColorSpace);
        Assert.False(m.Map.FlipY);
        var mesh = Assert.IsType<Ravia.Three.Addons.Loaders.GltfMesh>(asset.Scene.Children[0].Children[0]);
        Assert.Null(Assert.IsType<MeshStandardMaterial>(mesh.Material).Map);
        Assert.Contains(asset.Warnings, warning => warning.Contains("baseColorTexture skipped", StringComparison.Ordinal));
        Assert.Equal(0.5f, m.AlphaTest);
        Assert.Equal(2f, m.Map.Repeat.X);
        Assert.Equal(0.25f, m.Map.Rotation);
        Assert.True(float.IsPositiveInfinity(Assert.IsType<PerspectiveCamera>(Assert.Single(asset.Cameras)).Far));
        using var copy = asset.Scene.Clone();
        var original = Assert.IsType<DirectionalLight>(asset.Scene.Children[2].Children[0]);
        var clone = Assert.IsType<DirectionalLight>(copy.Children[2].Children[0]);
        Assert.NotSame(original.Target, clone.Target);
        Assert.Equal(1, clone.Children.Count);
        Assert.Same(clone.Children[0], clone.Target);
        asset.Dispose();
        Assert.Equal(live + 16, DecodedImageHandle.LiveBytes);
        copy.Dispose();
        Assert.Equal(live, DecodedImageHandle.LiveBytes);
        Assert.Equal(transient, AssetWorker.Transient.Used);
    }

    [Fact]
    public void DeferredViewsSurvivePressureUntilLastClaim()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        using var a = new WebGPURenderer();
        using var b = new WebGPURenderer();
        var source = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;
        var image = source.DecodedImage;
        Assert.NotNull(image);
        DecodeScheduler.Claim(source, a.Tracker);
        DecodeScheduler.Claim(source, a.Tracker);
        DecodeScheduler.Claim(source, b.Tracker);
        DecodeScheduler.FreeDecoded(source, true);
        DecodeScheduler.Unclaim(source, b.Tracker);
        DecodeScheduler.Unclaim(source, a.Tracker);
        DecodeScheduler.ReleaseUnclaimed();
        Assert.Same(image, source.DecodedImage);
        DecodeScheduler.Uploaded(source, a.Tracker);
        Assert.Null(source.DecodedImage);
        Assert.True(image.IsClosed);
    }

    [Fact]
    public void DroppedRecoveryPostReleasesPixelsWhileCloneSurvives()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        using var copy = asset.Scene.Clone();
        var source = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;
        DecodeScheduler.FreeDecoded(source, true);
        long baseline = AssetWorker.Transient.Used;
        DecodeScheduler.Request(source, null);
        Assert.True(SpinWait.SpinUntil(() => loop.HasPendingPost, TimeSpan.FromSeconds(5)));
        Assert.True(AssetWorker.Transient.Used > baseline);
        loop.Manager.Dispose();
        Assert.Equal(baseline, AssetWorker.Transient.Used);
        Assert.Equal(TextureLoadState.Failed, source.LoadState);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ImportedMetadataRepairReusesLivePixelsAndConvergesAfterRecovery(bool clear)
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        using var renderer = new WebGPURenderer();
        using var writer = new DrawListWriter();
        var texture = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!;
        var source = texture.Source;
        var original = source.DecodedImage;
        Assert.NotNull(original);
        long live = DecodedImageHandle.LiveBytes;
        int wakes = 0;
        renderer.TextureReady += _ => wakes++;
        void Draw(bool defer)
        {
            writer.Reset();
            renderer.Tracker.BeginFrame(writer);
            renderer.Tracker.PrepareTexture(texture, writer);
            renderer.Tracker.Commit(defer ? new RaviaThreeInfo { Flags = ThreeAbi.InfoUploadsDeferred } : default);
            writer.ReleasePins();
        }

        Draw(true);
        if (clear) texture.Image = null;
        else texture.Image!.Width++;
        Draw(true);
        Assert.Same(original, source.DecodedImage);
        Assert.Equal(1, source.ImportedClaims);
        Assert.Equal((original.Width, original.Height), (texture.Width, texture.Height));
        Draw(false);
        Assert.True(original.IsClosed);
        Assert.Equal(0, source.ImportedClaims);

        using var second = new WebGPURenderer();
        DecodeScheduler.Request(source, second);
        texture.Image = clear ? null : new TextureImage(17, 19);
        second.TextureReady += _ => wakes++;
        loop.Wait(() => source.LoadState == TextureLoadState.Ready && source.DecodedImage is not null);
        Assert.Equal(1, wakes);
        Assert.Equal(live, DecodedImageHandle.LiveBytes);
        Assert.Equal((original.Width, original.Height), (texture.Width, texture.Height));
        writer.Reset();
        second.Tracker.BeginFrame(writer);
        second.Tracker.PrepareTexture(texture, writer);
        second.Tracker.Commit(default);
        writer.ReleasePins();
        Assert.Null(source.DecodedImage);
        Assert.Equal(live - original.ByteCount, DecodedImageHandle.LiveBytes);
        Assert.Equal(TextureLoadState.Ready, source.LoadState);
        Assert.Equal(1, wakes);
    }

    [Fact]
    public void RebindingToAnEmptySourceRetiresOnlyThatDeferredView()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        using var renderer = new WebGPURenderer();
        using var writer = new DrawListWriter();
        var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
        var color = material.Map!;
        var sibling = material.MetalnessMap!;
        var source = color.Source;
        var tracker = renderer.Tracker;
        tracker.BeginFrame(writer);
        tracker.PrepareTexture(color, writer);
        tracker.PrepareTexture(sibling, writer);
        tracker.Commit(new RaviaThreeInfo { Flags = ThreeAbi.InfoUploadsDeferred });
        writer.ReleasePins();
        Assert.Equal(2, source.ImportedClaims);
        color.Source = new TextureSource();
        writer.Reset();
        tracker.BeginFrame(writer);
        tracker.PrepareTexture(color, writer);
        Assert.Equal(1, source.ImportedClaims);
        Assert.NotNull(source.DecodedImage);
        tracker.PrepareTexture(sibling, writer);
        tracker.Commit(default);
        writer.ReleasePins();
        Assert.Equal(0, source.ImportedClaims);
        Assert.Null(source.DecodedImage);
    }

    [Fact]
    public void RecoveryReadsImmutableOriginOnce()
    {
        using var loop = new DocumentTests.Loop();
        using var asset = SceneTests.Load(loop, "bindings.glb");
        var material = Assert.IsType<MeshStandardMaterial>(asset.Materials[0]);
        var source = material.Map!.Source;
        int generation = source.DecodeGeneration;
        DecodeScheduler.FreeDecoded(source, true);
        DecodeScheduler.Request(source, null);
        DecodeScheduler.Request(source, null);
        loop.Wait(() => source.LoadState == TextureLoadState.Ready);
        Assert.Equal(generation, source.DecodeGeneration);
        Assert.Equal(16L, source.DecodedImage!.ByteCount);
    }
}
