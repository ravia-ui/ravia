using System.Runtime.InteropServices;
using System.Text;
using Ravia.Three.Addons.Environments;
using Ravia.Three.Interop;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Textures;

public sealed class HDRLoaderTests
{
    internal static byte[] Header(string extent = "-Y 1 +X 1") =>
        Encoding.ASCII.GetBytes($"#?RADIANCE\n# test\nGAMMA=2.2\nEXPOSURE=2\nFORMAT=32-bit_rle_rgbe\n\n{extent}\n");

    internal static ImageSource Pixel(byte value = 255) =>
        ImageSource.FromBytes("radiance", (byte[])[.. Header(), value, 0, 0, 128]);

    [Fact]
    public void ObsoleteRgbeNameLoadsTheSameRadianceFile()
    {
        TextureLoaderTests.ResetDecodes();
#pragma warning disable CS0618 // This test must compile a call through the old RGBE name.
        HDRLoader loader = new RGBELoader();
#pragma warning restore CS0618
        DataTexture? completed = null;
        DataTexture texture = loader.Load(Path.Combine(GoldenScenes.Directory, "textures", "studio.hdr"),
            result => completed = result);
        try
        {
            DecodeWait.Settled(texture);
            Assert.Same(texture, completed);
            Assert.Equal(ThreeConstants.HalfFloatType, texture.Type);
            Assert.Equal((512, 256), (texture.Width, texture.Height));
        }
        finally
        {
            texture.Dispose();
            DecodeScheduler.ReleaseUnclaimed();
        }
    }

    [Fact]
    public void FlatHalf_MatchesTruncatedR186Bits_ClampsAndFrees()
    {
        long initial = RadiancePixels.LiveBytes;
        byte[] bytes = [.. Header("-Y 1 +X 3"), 1, 128, 255, 128, 255, 0, 255, 255, 255, 255, 255, 112];
        DecodedSourceImage view = RadianceDecoder.Decode(bytes, ThreeConstants.HalfFloatType, 3, 24, default);
        using (view.Handle)
        {
            Assert.True(view.TryGetPixels(out ulong address, out ulong count));
            Assert.NotEqual(0UL, address);
            Assert.Equal(24UL, count);
            Span<ushort> px = MemoryMarshal.Cast<byte, ushort>(((RadiancePixels)view.Handle).Bytes);
            Assert.Equal(0x1c04, px[0]);
            Assert.Equal(0x3804, px[1]);
            Assert.Equal(0x3c00, px[2]);
            Assert.Equal(0x3c00, px[3]);
            Assert.Equal(0x7bff, px[4]);
            Assert.Equal(0x0100, px[8]);
        }

        Assert.Equal(initial, RadiancePixels.LiveBytes);
        Assert.False(view.TryGetPixels(out _, out _));
    }

    [Fact]
    public void Scanline_FloatIncludesMixedRuns()
    {
        byte[] bytes = [.. "#?RGBE\r\nFORMAT=32-bit_rle_rgbe\r\n\r\n-Y 1 +X 8\r\n"u8,
            2, 2, 0, 8, 130, 255, 6, 10, 20, 30, 40, 50, 60, 136, 0, 136, 128, 136, 129];
        DecodedSourceImage view = RadianceDecoder.Decode(bytes, ThreeConstants.FloatType, 8, 128, default);
        using (view.Handle)
        {
            Span<float> pixels = MemoryMarshal.Cast<byte, float>(((RadiancePixels)view.Handle).Bytes);
            Assert.Equal(2, pixels[0]);
            Assert.Equal(256f / 255, pixels[2]);
            Assert.Equal(1, pixels[3]);
            Assert.Equal(120f / 255, pixels[28]);
        }
    }

    [Fact]
    public void MalformedInputNeverRetainsPixels()
    {
        long initial = RadiancePixels.LiveBytes;
        byte[] scanline = [.. Header("-Y 1 +X 8"), 2, 2, 0, 8, 136, 255, 136, 255, 136, 255, 136, 128];
        byte[][] malformed =
        [
            [], "#?BAD\n"u8.ToArray(), "#?RGBE\n"u8.ToArray(), "#?RGBE\nFORMAT=no\n"u8.ToArray(),
            [.. Header("+Y 1 +X 1")], [.. Header("-Y 1 -X 1")], [.. Header("-Y 0 +X 10")],
            [.. Header("-Y 2 +X a")], [.. Header("-Y 1 +X 5000")], [.. Header(), 0, 1, 2],
            [.. Header("-Y 1 +X 8"), 2, 2, 0, 7, 136, 255, 136, 255, 136, 255, 136, 128],
            [.. scanline[..^8], 0, 255, 136, 255, 136, 255, 136, 128],
            [.. scanline[..^8], 137, 255, 136, 255, 136, 255, 136, 128],
            [.. scanline[..^2], 8, 1], [.. scanline[..^2], 132, 1], [.. scanline, 0],
        ];
        foreach (byte[] bytes in malformed)
        {
            Assert.Throws<InvalidDataException>(() => RadianceDecoder.Decode(bytes, ThreeConstants.HalfFloatType, 4096, 1024, default));
        }

        Assert.Throws<InvalidDataException>(() => RadianceDecoder.Decode(scanline, ThreeConstants.HalfFloatType, 8, 63, default));
        Assert.Equal(initial, RadiancePixels.LiveBytes);
    }

    [Fact]
    public async Task LoadAsync_UsesTypedCompletionAndCancellation()
    {
        TextureLoaderTests.ResetDecodes();
        var loader = new HDRLoader();
        Assert.Throws<ArgumentOutOfRangeException>(() => loader.SetDataType(ThreeConstants.UnsignedByteType));
        Task<DataTexture> first = loader.LoadAsync(Pixel());
        Assert.Same(loader, loader.SetDataType(ThreeConstants.FloatType));
        DecodeWait.Until(() => first.IsCompleted);
        DataTexture loaded = await first;
        Assert.Equal(ThreeConstants.HalfFloatType, loaded.Type);
        Assert.Equal(ColorSpace.LinearSRGB, loaded.ColorSpace);
        Assert.True(loaded.FlipY);
        Assert.False(loaded.GenerateMipmaps);
        Assert.Null(loaded.Image!.Data);
        Assert.Equal(8, RadiancePixels.LiveBytes);
        Assert.Equal(1, DecodeScheduler.ReleaseUnclaimed());
        Assert.Equal(0, RadiancePixels.LiveBytes);
        Task<DataTexture> panorama = loader.LoadAsync(Path.Combine(GoldenScenes.Directory, "textures", "studio.hdr"));
        DecodeWait.Until(() => panorama.IsCompleted);
        DataTexture result = await panorama;
        Assert.Equal(ThreeConstants.FloatType, result.Type);
        Assert.Equal(512, result.Width);
        Assert.Equal(256, result.Height);
        Assert.Equal(512 * 256 * 16, RadiancePixels.LiveBytes);
        DecodeScheduler.FreeDecoded(result.Source, true);

        Task<DataTexture> invalid = loader.LoadAsync(ImageSource.FromBytes("bad", new byte[] { 1 }));
        DecodeWait.Until(() => invalid.IsCompleted);
        await Assert.ThrowsAsync<InvalidDataException>(() => invalid);
        Assert.True(loader.LoadAsync(Pixel(), new CancellationToken(true)).IsCanceled);
    }

    [Fact]
    public void ContextFreeLoaderDisposesStaleResultsAndBorrowsUntilSubmit()
    {
        TextureLoaderTests.ResetDecodes();
        var loader = new HDRLoader();
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            int calls = 0;
            DataTexture dropped = loader.Load(Pixel(), _ => calls++);
            dropped.Dispose();
            DataTexture hdr = loader.Load(Pixel(), _ => calls++);
            DecodeWait.Settled(hdr);
            DecodeWait.Idle();
            Assert.Equal(1, calls);
            Assert.Equal(8, RadiancePixels.LiveBytes);
            var tracker = new ResourceTracker();
            using var writer = new DrawListWriter();
            try
            {
                tracker.BeginFrame(writer);
                tracker.PrepareTexture(hdr, writer);
                Assert.Equal(1, writer.DecodedRefCount);
                Assert.Equal(8, tracker.TextureBytes);
                tracker.Commit(default);
                Assert.Equal(8, RadiancePixels.LiveBytes);
                writer.ReleasePins();
                Assert.Equal(0, RadiancePixels.LiveBytes);
            }
            finally
            {
                tracker.Dispose();
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            DecodeScheduler.ReleaseUnclaimed();
        }
    }

    [Theory]
    [InlineData("abandon")]
    [InlineData("release")]
    [InlineData("purge")]
    public void DeferredHdrClaimEndsWithTheLastConsumer(string action)
    {
        TextureLoaderTests.ResetDecodes();
        var hdr = new HDRLoader().Load(Pixel());
        DecodeWait.Settled(hdr);
        var tracker = new ResourceTracker();
        using var writer = new DrawListWriter();
        try
        {
            tracker.BeginFrame(writer);
            tracker.PrepareTexture(hdr, writer);
            if (action == "abandon") tracker.Abandon(requeueReleases: true);
            else tracker.Commit(new RaviaThreeInfo { Flags = ThreeAbi.InfoUploadsDeferred });
            writer.ReleasePins();
            if (action == "release")
            {
                hdr.Dispose();
                writer.Reset();
                tracker.BeginFrame(writer);
                tracker.Commit(default);
            }
            if (action == "purge") tracker.PurgeTextures();
            Assert.Equal(0, RadiancePixels.LiveBytes);
        }
        finally
        {
            tracker.Dispose();
            hdr.Dispose();
        }
    }

    [Fact]
    public void RoomUsesSharedBoxGeometryAndOnlyDisposesOwnedResources()
    {
        using var room = new RoomEnvironment();
        Assert.Equal(-3.5f, room.Position.Y);
        Assert.Equal(14, room.Children.Count);
        Assert.Equal(900, Assert.IsType<PointLight>(room.Children[0]).Intensity);
        var box = Assert.IsType<Mesh>(room.Children[2]);
        Assert.Same(box.Geometry, Assert.IsType<Mesh>(room.Children[7]).Geometry);
        Assert.Same(box.Material, Assert.IsType<Mesh>(room.Children[7]).Material);
        Assert.Equal(100, Assert.IsType<MeshLambertMaterial>(Assert.IsType<Mesh>(room.Children[13]).Material).EmissiveIntensity);
        var extra = new Mesh(new BoxGeometry(), new MeshBasicMaterial());
        room.Add(extra);
        room.Dispose();
        Assert.True(box.Material!.IsDisposed);
        Assert.False(extra.Material!.IsDisposed);
    }
}
