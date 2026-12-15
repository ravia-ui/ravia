using Ravia.Three.Interop;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Textures;

public sealed class CubeTextureTests
{
    private static readonly string Directory = Path.Combine(GoldenScenes.Directory, "textures");

    private static TextureImage[] Faces() =>
        Enumerable.Range(0, 6).Select(i => new TextureImage(1, 1, new byte[] { (byte)i, 0, 0, 255 })).ToArray();

    [Fact]
    public void ConstructorsRequireUniformSquareFacesAndShareOnlyTheSource()
    {
        CubeTexture empty = new();
        Assert.True(empty.Images.IsEmpty);
        Assert.False(empty.FlipY);
        Assert.Equal(ThreeConstants.CubeReflectionMapping, empty.Mapping);
        TextureImage[] faces = Faces();
        var cube = new CubeTexture(faces);
        Assert.Same(faces[0], cube.Image);
        Assert.Same(cube.Source, cube.Clone().Source);
        Assert.Throws<ArgumentException>(() => new CubeTexture(faces[..5]));
        faces[1] = new TextureImage(1, 2, new byte[8]);
        Assert.Throws<ArgumentException>(() => new CubeTexture(faces));
        Assert.Equal(1, cube.Images[1].Height);
        faces[1] = new TextureImage(1, 1, new Half[4]);
        Assert.Throws<ArgumentException>(() => new CubeTexture(faces));
        faces[1] = new TextureImage(1, 1, new byte[3]);
        Assert.Throws<ArgumentException>(() => new CubeTexture(faces));
        var half = new CubeTexture(Enumerable.Repeat(new TextureImage(1, 1, new Half[4]), 6).ToArray());
        Assert.Equal(ThreeConstants.HalfFloatType, half.Type);
    }

    [Fact]
    public async Task HdrFacesPublishTogetherAndReloadAfterTheLastClaim()
    {
        TextureLoaderTests.ResetDecodes();
        var loader = new CubeTextureLoader { Path = Directory };
        string[] paths = ["px.hdr", "nx.hdr", "py.hdr", "ny.hdr", "pz.hdr", "nz.hdr"];
        Task<CubeTexture> task = loader.LoadAsync(paths);
        DecodeWait.Until(() => task.IsCompleted);
        CubeTexture cube = await task;
        Assert.Equal(6, cube.Images.Length);
        Assert.Equal(128, cube.Width);
        Assert.Equal(ThreeConstants.HalfFloatType, cube.Type);
        Assert.Equal(ColorSpace.LinearSRGB, cube.ColorSpace);
        Assert.False(cube.FlipY);
        Assert.False(cube.GenerateMipmaps);
        Assert.Equal(ThreeConstants.LinearFilter, cube.MinFilter);
        TextureSource source = cube.Source;
        Assert.Equal(128 * 128 * 8 * 6, RadiancePixels.LiveBytes);
        var a = new ResourceTracker();
        var b = new ResourceTracker();
        DecodeScheduler.Claim(source, a);
        DecodeScheduler.Claim(source, b);
        DecodeScheduler.Uploaded(source, a);
        Assert.True(source.HasPixels);
        Assert.Equal(0, DecodeScheduler.ReleaseUnclaimed());
        DecodeScheduler.Uploaded(source, b);
        Assert.False(source.HasPixels);
        Assert.Equal(0, RadiancePixels.LiveBytes);
        int generation = source.DecodeGeneration;
        DecodeScheduler.Request(source, null);
        DecodeWait.Settled(cube);
        Assert.Equal(generation, source.DecodeGeneration);
        Assert.Equal(6, cube.Images.Length);
        Assert.True(source.HasPixels);
        Assert.Equal(1, DecodeScheduler.ReleaseUnclaimed());
        Assert.Equal(0, RadiancePixels.LiveBytes);
    }

    [Fact]
    public void MixedFormatOrBadLastFaceNeverPublishPartialResults()
    {
        TextureLoaderTests.ResetDecodes();
        var loader = new CubeTextureLoader();
        var faces = Enumerable.Repeat(HDRLoaderTests.Pixel(), 6).ToArray();
        Assert.Throws<ArgumentException>(() => loader.Load(faces[..5]));
        Assert.Throws<ArgumentException>(() => loader.Load(new[] { "px.hdr" }));
        ImageSource[] invalid =
        [
            ImageSource.FromFile(Path.Combine(Directory, "uv_grid.png")),
            ImageSource.FromBytes("broken", HDRLoaderTests.Header()),
            ImageSource.FromBytes("not square", (byte[])[.. HDRLoaderTests.Header("-Y 1 +X 2"), 255, 0, 0, 128, 255, 0, 0, 128]),
        ];
        foreach (ImageSource bad in invalid)
        {
            faces[5] = bad;
            int calls = 0;
            Exception? failure = null;
            CubeTexture result = loader.Load(faces, _ => calls++, error => failure = error);
            faces[5] = HDRLoaderTests.Pixel();
            DecodeWait.Settled(result);
            Assert.Equal(0, calls);
            Assert.IsType<InvalidDataException>(failure);
            Assert.True(result.Images.IsEmpty);
            Assert.Null(result.Image);
            Assert.Equal(0, RadiancePixels.LiveBytes);
        }
    }

    [Fact]
    public async Task CancellationAndInvalidSizesAreAtomic()
    {
        var loader = new CubeTextureLoader();
        ImageSource[] images = Enumerable.Repeat(HDRLoaderTests.Pixel(), 6).ToArray();
        Assert.True(loader.LoadAsync(images, new CancellationToken(true)).IsCanceled);
        using var cts = new CancellationTokenSource();
        Task<CubeTexture> task = loader.LoadAsync(images, cts.Token);
        cts.Cancel();
        DecodeWait.Until(() => task.IsCompleted);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(0, RadiancePixels.LiveBytes);

        images[5] = ImageSource.FromFile(Path.Combine(Directory, "studio.hdr"));
        task = loader.LoadAsync(images);
        DecodeWait.Until(() => task.IsCompleted);
        await Assert.ThrowsAsync<InvalidDataException>(() => task);
        Assert.Equal(0, RadiancePixels.LiveBytes);
    }

    [Fact]
    public unsafe void CubeUploadPinsAllFacesAndRetainsLastGenerationOnFailure()
    {
        var tracker = new ResourceTracker();
        using var writer = new DrawListWriter();
        try
        {
            var cube = new CubeTexture(Faces()) { GenerateMipmaps = false };
            tracker.BeginFrame(writer);
            uint id = tracker.PrepareCube(cube, writer);
            Assert.Equal(id, tracker.PrepareCube(cube, writer));
            Assert.Equal(6, writer.TextureCount);
            Assert.Equal(6, writer.PinCount);
            for (int i = 0; i < 6; i++)
            {
                Assert.Equal(id, writer.Textures[i].Slot);
                Assert.Equal(i, *(byte*)writer.Textures[i].Data);
            }

            SetResult(writer, 1);
            tracker.Commit(default);
            Assert.Equal(24, tracker.TextureBytes);
            int version = tracker.GetTextureSlot(cube).Version;
            writer.Reset();
            tracker.BeginFrame(writer);
            tracker.PrepareCube(cube, writer);
            Assert.Equal(0, writer.TextureCount);
            tracker.Commit(default);
            writer.Reset();
            tracker.BeginFrame(writer);
            cube.NeedsUpdate = true;
            tracker.PrepareCube(cube, writer);
            Assert.Equal(48, tracker.TextureBytes);
            SetResult(writer, 2);
            tracker.Commit(default);
            Assert.Equal(24, tracker.TextureBytes);
            Assert.Equal(version, tracker.GetTextureSlot(cube).Version);
            writer.Reset();
            tracker.BeginFrame(writer);
            cube.NeedsUpdate = true;
            tracker.PrepareCube(cube, writer);
            tracker.Abandon(requeueReleases: true);
            Assert.Equal(24, tracker.TextureBytes);
        }
        finally
        {
            tracker.Dispose();
        }
    }

    [Fact]
    public unsafe void LdrSamplerChangeUsesOnePixelFreeDescriptor()
    {
        TextureLoaderTests.ResetDecodes();
        var loader = new CubeTextureLoader { Path = Directory };
        CubeTexture cube = loader.Load(Enumerable.Repeat("uv_grid.png", 6).ToArray());
        Assert.True(cube.Images.IsEmpty);
        DecodeWait.Settled(cube);
        Assert.Equal(6, DecodedImageHandle.Live);
        Assert.Equal(ThreeConstants.UnsignedByteType, cube.Type);
        var tracker = new ResourceTracker();
        using var writer = new DrawListWriter();
        try
        {
            tracker.BeginFrame(writer);
            tracker.PrepareCube(cube, writer);
            Assert.Equal(6, writer.DecodedRefCount);
            SetResult(writer, 1);
            tracker.Commit(default);
            writer.Reset();
            Assert.Equal(0, DecodedImageHandle.Live);
            tracker.BeginFrame(writer);
            cube.WrapS = ThreeConstants.RepeatWrapping;
            cube.NeedsUpdate = true;
            tracker.PrepareCube(cube, writer);
            Assert.Equal(1, writer.TextureCount);
            Assert.Equal(0UL, writer.Textures[0].Data);
            Assert.Equal(0UL, writer.Textures[0].ByteLen);
            Assert.Equal(1u, SetResult(writer, 1));
            tracker.Commit(default);
            Assert.Equal(TextureLoadState.Ready, cube.Source.LoadState);
            Assert.False(cube.Source.HasPixels);
            DecodeWait.Idle();
        }
        finally
        {
            tracker.Dispose();
        }
    }

    [Fact]
    public void BudgetRefusalAndInvalidLastFaceKeepPriorPixelsAndCharge()
    {
        long cap = TextureBudget.MaxBytes;
        var tracker = new ResourceTracker();
        using var writer = new DrawListWriter();
        try
        {
            var cube = new CubeTexture(Faces()) { GenerateMipmaps = false };
            tracker.BeginFrame(writer);
            tracker.PrepareCube(cube, writer);
            SetResult(writer, 1);
            tracker.Commit(default);
            // Only this resident cube fits, even if trying to reserve the replacement
            // also reclaims textures from orphaned renderers.
            Assert.Equal(24, tracker.TextureBytes);
            TextureBudget.MaxBytes = tracker.TextureBytes;
            writer.Reset();
            tracker.BeginFrame(writer);
            cube.NeedsUpdate = true;
            tracker.PrepareCube(cube, writer);
            Assert.True(tracker.TexturesOverBudget);
            Assert.Equal(0, writer.TextureCount);
            Assert.Equal(1, tracker.FrameErrors);
            tracker.Commit(default);
            Assert.Equal(24, tracker.TextureBytes);
            Assert.True(tracker.GetTextureSlot(cube).Resident);

            tracker.BeginFrame(writer);
            tracker.PrepareCube(cube, writer);
            Assert.Equal(0, tracker.FrameErrors);
            Assert.Equal(0, writer.TextureCount);
            tracker.Commit(default);
            TextureBudget.MaxBytes = cap;
            tracker.BeginFrame(writer);
            cube.Images[5].Width++;
            cube.NeedsUpdate = true;
            tracker.PrepareCube(cube, writer);
            Assert.Equal(1, tracker.FrameErrors);
            Assert.Equal(0, writer.TextureCount);
            tracker.Commit(default);
            Assert.Equal(24, tracker.TextureBytes);
            Assert.True(tracker.GetTextureSlot(cube).Resident);
        }
        finally
        {
            TextureBudget.MaxBytes = cap;
            tracker.Dispose();
        }
    }

    [Fact]
    public void PendingCloneReceivesHdrDefaultsAndDeferredSubmitKeepsItsClaim()
    {
        TextureLoaderTests.ResetDecodes();
        CubeTexture original = new CubeTextureLoader().Load(Enumerable.Repeat(HDRLoaderTests.Pixel(), 6).ToArray());
        CubeTexture clone = original.Clone();
        var tracker = new ResourceTracker();
        using var writer = new DrawListWriter();
        try
        {
            tracker.BeginFrame(writer);
            tracker.PrepareCube(clone, writer);
            Assert.Equal(0, writer.TextureCount);
            tracker.Commit(default);
            DecodeWait.Settled(clone);
            Assert.Equal(ThreeConstants.HalfFloatType, clone.Type);
            Assert.False(clone.GenerateMipmaps);
            tracker.BeginFrame(writer);
            tracker.PrepareCube(clone, writer);
            Assert.Equal(6, writer.DecodedRefCount);
            tracker.Commit(new RaviaThreeInfo { Flags = ThreeAbi.InfoUploadsDeferred });
            writer.Reset();
            Assert.Equal(0, tracker.TextureBytes);
            Assert.Equal(0, DecodeScheduler.ReleaseUnclaimed());
            tracker.BeginFrame(writer);
            tracker.PrepareCube(clone, writer);
            SetResult(writer, 1);
            tracker.Commit(default);
            writer.ReleasePins();
            Assert.Equal(48, tracker.TextureBytes);
            Assert.Equal(0, RadiancePixels.LiveBytes);
        }
        finally
        {
            tracker.Dispose();
        }
    }

    private static unsafe uint SetResult(DrawListWriter writer, uint result)
    {
        RaviaThreeFrameDesc frame = default;
        writer.ResolveEnvironment(ref frame);
        Assert.Equal(1u, frame.EnvironmentCount);
        var row = (RaviaThreeEnvironmentRecord*)frame.Environment;
        Assert.Equal(3u, row->Kind);
        *(uint*)row->Result = result;
        return row->Flags;
    }
}
