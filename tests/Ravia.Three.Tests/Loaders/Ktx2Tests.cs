using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-3 matrix rows 1–4 (managed half): KTX2Loader loads every precompressed format with its levels and
/// colour space, reports stable failure codes with the KTX2 pointer, returns its reservations, and a vkFormat-0 file whose model is not ETC1S or UASTC
/// is "Unsupported" (Basis files: <see cref="Ktx2BasisTests"/>).
/// </summary>
public sealed class Ktx2Tests
{
    /// <summary>A file store the tests can edit between loads (recipe re-open).</summary>
    internal sealed class Store
    {
        internal readonly Dictionary<string, byte[]> Files = [];
        internal int Opens;
        private long _bytesRead;

        /// <summary>Hands out forward-only streams (an asset pack that cannot seek).</summary>
        internal bool ForwardOnly { get; set; }

        /// <summary>Bytes read from every stream handed out.</summary>
        internal long BytesRead => Interlocked.Read(ref _bytesRead);

        internal Stream? Open(string package, string path)
        {
            Opens++;
            return Files.TryGetValue(path, out byte[]? bytes) ? new Counting(this, bytes, ForwardOnly) : null;
        }

        // A wrapper (not a MemoryStream subclass): MemoryStream's async and span reads call back into its other
        // overloads for derived types, which would count one read several times.
        private sealed class Counting(Store store, byte[] bytes, bool forwardOnly) : Stream
        {
            private readonly MemoryStream _inner = new(bytes, writable: false);

            public override bool CanRead => true;
            public override bool CanSeek => !forwardOnly;
            public override bool CanWrite => false;
            public override long Length => forwardOnly ? throw new NotSupportedException() : _inner.Length;

            public override long Position
            {
                get => forwardOnly ? throw new NotSupportedException() : _inner.Position;
                set => _inner.Position = forwardOnly ? throw new NotSupportedException() : value;
            }

            public override long Seek(long offset, SeekOrigin origin) =>
                forwardOnly ? throw new NotSupportedException() : _inner.Seek(offset, origin);

            public override int Read(byte[] buffer, int offset, int count) => Count(_inner.Read(buffer, offset, count));

            public override int Read(Span<byte> buffer) => Count(_inner.Read(buffer));

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(Count(_inner.Read(buffer.Span)));

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                Task.FromResult(Count(_inner.Read(buffer, offset, count)));

            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing) _inner.Dispose();
                base.Dispose(disposing);
            }

            private int Count(int read)
            {
                Interlocked.Add(ref store._bytesRead, read);
                return read;
            }
        }
    }

    internal static CompressedTexture Load(DocumentTests.Loop loop, KTX2Loader loader, string path)
    {
        var task = loader.LoadAsync("asset://Demo/" + path);
        loop.Wait(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    internal static Ktx2LoadException Fails(DocumentTests.Loop loop, KTX2Loader loader, string path)
    {
        var task = loader.LoadAsync("asset://Demo/" + path);
        loop.Wait(() => task.IsCompleted);
        return Assert.Throws<Ktx2LoadException>(() => task.GetAwaiter().GetResult());
    }

    [Theory]
    [InlineData(Ktx2Fixture.Astc, CompressedTextureFormat.Astc4x4, ThreeAbi.TexAstc4x4, false)]
    [InlineData(Ktx2Fixture.AstcSrgb, CompressedTextureFormat.Astc4x4, ThreeAbi.TexAstc4x4, true)]
    [InlineData(Ktx2Fixture.Bc7, CompressedTextureFormat.Bc7, ThreeAbi.TexBc7, false)]
    [InlineData(Ktx2Fixture.Bc7Srgb, CompressedTextureFormat.Bc7, ThreeAbi.TexBc7, true)]
    [InlineData(Ktx2Fixture.Etc2, CompressedTextureFormat.Etc2Rgba8, ThreeAbi.TexEtc2Rgba8, false)]
    [InlineData(Ktx2Fixture.Etc2Srgb, CompressedTextureFormat.Etc2Rgba8, ThreeAbi.TexEtc2Rgba8, true)]
    [InlineData(Ktx2Fixture.Rgba8, CompressedTextureFormat.Rgba8, ThreeAbi.TexRgba8Chain, false)]
    [InlineData(Ktx2Fixture.Rgba8Srgb, CompressedTextureFormat.Rgba8, ThreeAbi.TexRgba8Chain, true)]
    public void EveryFormatLoadsItsFullChainLargestFirst(uint vk, CompressedTextureFormat format, uint id, bool srgb)
    {
        using var loop = new DocumentTests.Loop();
        var store = new Store();
        var file = Ktx2Fixture.Solid(vk, 16, 8, Ktx2Fixture.FullLevels(16, 8), 201, 65, 33);
        store.Files["a.ktx2"] = file.Bytes();
        long retained = AssetWorker.Retained.Used;
        long transient = AssetWorker.Transient.Used;
        var loader = new KTX2Loader(store.Open, loop.Manager);
        CompressedTexture texture = Load(loop, loader, "a.ktx2");
        CompressedChain chain = texture.Source.Compressed!;
        Assert.Equal(format, texture.CompressedFormat);
        Assert.Equal(5, texture.LevelCount);
        Assert.Equal(id, chain.Format);
        Assert.Equal(srgb, chain.Srgb);
        Assert.Equal(srgb ? ColorSpace.SRGB : ColorSpace.NoColorSpace, texture.ColorSpace);
        Assert.Equal((16, 8), (texture.Image!.Width, texture.Image.Height));
        Assert.Equal(file.Chain(), chain.Data!.ToArray());
        Assert.Equal(CompressedTextureFallback.None, texture.FallbackReason);
        Assert.False(texture.FlipY);
        Assert.False(texture.GenerateMipmaps);
        Assert.Equal(retained + chain.Data!.Length, AssetWorker.Retained.Used);
        Assert.Equal(transient, AssetWorker.Transient.Used);
        Assert.Equal("a.ktx2", texture.Name);

        var clone = (CompressedTexture)texture.Clone();
        Assert.Same(texture.Source, clone.Source);
        chain.Drop();
        Assert.Null(chain.Data);
        Assert.Equal(retained, AssetWorker.Retained.Used);
        chain.Drop();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void SingleLevelAndUncompressedWithoutLevels()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Store();
        store.Files["one.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Bc7, 8, 8, 1, 1, 3, 5).Bytes();
        store.Files["gen.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Rgba8, 8, 4, 0, 1, 3, 5).Bytes();
        var loader = new KTX2Loader(store.Open, loop.Manager);
        CompressedTexture one = Load(loop, loader, "one.ktx2");
        Assert.Equal(1, one.LevelCount);
        Assert.Equal(ThreeConstants.LinearFilter, one.MinFilter);
        CompressedTexture generated = Load(loop, loader, "gen.ktx2");
        Assert.Equal(ThreeAbi.TexRgba8, generated.Source.Compressed!.Format);
        Assert.Equal(CompressedTextureFormat.Rgba8, generated.CompressedFormat);
        Assert.Equal(4, generated.LevelCount);
        Assert.Equal(ThreeConstants.LinearMipmapLinearFilter, generated.MinFilter);
        Assert.Equal(8 * 4 * 4, generated.Source.Compressed.Data!.Length);
        one.Source.Compressed!.Drop();
        generated.Source.Compressed.Drop();
    }

    [Fact]
    public void FailuresKeepStableCodesPointersAndReservations()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Store();
        var valid = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 4, 9, 9, 9);
        byte[] truncated = valid.Bytes()[..100];
        var typeSize = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 4, 9, 9, 9);
        typeSize.TypeSize = 2;
        var basis = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 1, 9, 9, 9);
        basis.VkFormat = 0;
        var cube = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 1, 9, 9, 9);
        cube.Faces = 6;
        var partial = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 4, 9, 9, 9);
        partial.LevelCount = 2;
        partial.Levels.RemoveRange(2, 2);
        var odd = Ktx2Fixture.Solid(Ktx2Fixture.Bc7, 6, 8, 1, 9, 9, 9);
        var zstd = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 1, 9, 9, 9);
        zstd.Scheme = 2;
        var array = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 1, 9, 9, 9);
        array.Layers = 2;
        var volume = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 1, 9, 9, 9);
        volume.Depth = 2;
        store.Files["zstd.ktx2"] = zstd.Bytes();
        store.Files["array.ktx2"] = array.Bytes();
        store.Files["volume.ktx2"] = volume.Bytes();
        store.Files["truncated.ktx2"] = truncated;
        store.Files["typesize.ktx2"] = typeSize.Bytes();
        store.Files["basis.ktx2"] = basis.Bytes();
        store.Files["cube.ktx2"] = cube.Bytes();
        store.Files["partial.ktx2"] = partial.Bytes();
        store.Files["odd.ktx2"] = odd.Bytes();
        store.Files["tiny.ktx2"] = new byte[12];
        byte[] huge = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 8, 8, 1, 9, 9, 9).Bytes();
        huge[23] = 0x80;
        store.Files["huge.ktx2"] = huge;
        long retained = AssetWorker.Retained.Used;
        long transient = AssetWorker.Transient.Used;
        long assets = F3Admission.Assets.Used;
        var loader = new KTX2Loader(store.Open, loop.Manager);

        Assert.Equal("Malformed", Fails(loop, loader, "truncated.ktx2").Code);
        var size = Fails(loop, loader, "typesize.ktx2");
        Assert.Equal(("Malformed", "/typeSize"), (size.Code, size.Pointer));
        Assert.Equal("asset://Demo/typesize.ktx2", size.Location);
        Assert.Contains("/typeSize", size.Message, StringComparison.Ordinal);
        var unsupported = Fails(loop, loader, "basis.ktx2");
        Assert.Equal(("Unsupported", "/dfd/basic"), (unsupported.Code, unsupported.Pointer));
        Assert.Equal("Unsupported", Fails(loop, loader, "cube.ktx2").Code);
        Assert.Equal("Malformed", Fails(loop, loader, "partial.ktx2").Code);
        Assert.Equal("Unsupported", Fails(loop, loader, "odd.ktx2").Code);
        Assert.Equal(("Unsupported", "/supercompressionScheme"), (Fails(loop, loader, "zstd.ktx2").Code, Fails(loop, loader, "zstd.ktx2").Pointer));
        Assert.Equal("Unsupported", Fails(loop, loader, "array.ktx2").Code);
        Assert.Equal("Unsupported", Fails(loop, loader, "volume.ktx2").Code);
        Assert.Equal("Malformed", Fails(loop, loader, "tiny.ktx2").Code);
        Assert.Equal("Malformed", Fails(loop, loader, "huge.ktx2").Code);
        Assert.Equal("MissingAsset", Fails(loop, loader, "absent.ktx2").Code);
        var invalid = loader.LoadAsync("asset://Demo/../x\u0001.ktx2");
        Assert.Equal("InvalidSource", Assert.Throws<Ktx2LoadException>(() => invalid.GetAwaiter().GetResult()).Code);
        var http = loader.LoadAsync("https://example.invalid/a.ktx2");
        loop.Wait(() => http.IsCompleted);
        Assert.Equal("HttpDisabled", Assert.Throws<Ktx2LoadException>(() => http.GetAwaiter().GetResult()).Code);

        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Equal(transient, AssetWorker.Transient.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);
        Assert.IsType<ArgumentNullException>(loader.LoadAsync(null!).Exception?.InnerException);
        Assert.Throws<ArgumentNullException>(() => loader.DetectSupport(null!));
        Assert.Throws<ArgumentNullException>(() => new KTX2Loader(null!, loop.Manager));
        Assert.Throws<ArgumentNullException>(() => new KTX2Loader(store.Open, null!));
    }

    /// <summary>A stream or HTTP handler that fails in the transport.</summary>
    private sealed class Broken(Exception error) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            error is HttpRequestException
                ? Task.FromException<HttpResponseMessage>(error)
                : Task.FromResult(new HttpResponseMessage { RequestMessage = request, Content = new StreamContent(new Body(error)) });

        internal sealed class Body(Exception error) : MemoryStream
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                ValueTask.FromException<int>(error);
        }
    }

    [Theory]
    [InlineData("request", "HttpFailure")]
    [InlineData("body", "HttpFailure")]
    [InlineData("asset", "LoadFailed")]
    [InlineData("open", "LoadFailed")]
    public void TransportExceptionsMapToStableCodes(string where, string code)
    {
        using var loop = new DocumentTests.Loop();
        using var http = new HttpClient(new Broken(where == "request" ? new HttpRequestException("no route") : new IOException("reset")));
        var loader = new KTX2Loader(
            (_, _) => where == "open" ? throw new FileNotFoundException("gone") : new Broken.Body(new IOException("disk")), loop.Manager, http);
        var held = (AssetWorker.Retained.Used, AssetWorker.Transient.Used, F3Admission.Assets.Used);
        string url = where is "asset" or "open" ? "asset://Demo/a.ktx2" : "https://example.invalid/a.ktx2?key=1";
        var task = loader.LoadAsync(url);
        loop.Wait(() => task.IsCompleted);
        var error = Assert.Throws<Ktx2LoadException>(() => task.GetAwaiter().GetResult());
        Assert.Equal((code, url.Split('?')[0]), (error.Code, error.Location));
        Assert.Equal(held, (AssetWorker.Retained.Used, AssetWorker.Transient.Used, F3Admission.Assets.Used));
        Assert.Equal(1, AssetWorker.Worker.CurrentCount);
    }

    [Fact]
    public void CancellationReturnsEveryReservation()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Store();
        store.Files["a.ktx2"] = Ktx2Fixture.Solid(Ktx2Fixture.Astc, 64, 64, 7, 1, 1, 1).Bytes();
        long retained = AssetWorker.Retained.Used;
        var loader = new KTX2Loader(store.Open, loop.Manager);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var task = loader.LoadAsync("asset://Demo/a.ktx2", stop.Token);
        loop.Wait(() => task.IsCompleted);
        Assert.True(task.IsCanceled);
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    /// <summary>A stream that breaks because the load was cancelled ends as cancellation, not as a transport failure.</summary>
    [Fact]
    public void AStreamThatBreaksDuringCancellationIsCancelled()
    {
        using var loop = new DocumentTests.Loop();
        using var stop = new CancellationTokenSource();
        long transient = AssetWorker.Transient.Used;
        var loader = new KTX2Loader((_, _) =>
        {
            stop.Cancel();
            throw new IOException("closed");
        }, loop.Manager);
        var task = loader.LoadAsync("asset://Demo/a.ktx2", stop.Token);
        loop.Wait(() => task.IsCompleted);
        Assert.True(task.IsCanceled, task.Exception?.InnerException?.GetType().Name);
        Assert.Equal(transient, AssetWorker.Transient.Used);
    }

    [Fact]
    public void DetectSupportBeforeTheDeviceIsReadyValidatesOnly()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Store();
        var loader = new KTX2Loader(store.Open, loop.Manager);
        Assert.Equal(Ktx2Job.PreReady | Ktx2Job.AllFormats, loader.Mask);
        using var renderer = new WebGPURenderer();
        Assert.Same(loader, loader.DetectSupport(renderer));
        Assert.False(renderer.DeviceReady);
        Assert.Equal(Ktx2Job.PreReady | Ktx2Job.AllFormats, loader.Mask);
    }

    [Fact]
    public void HashIsStableAndOrderSensitive()
    {
        Assert.Equal(Ktx2Job.Hash([1, 2, 3]), Ktx2Job.Hash([1, 2, 3]));
        Assert.NotEqual(Ktx2Job.Hash([1, 2, 3]), Ktx2Job.Hash([3, 2, 1]));
        Assert.Equal(unchecked((long)14695981039346656037), Ktx2Job.Hash([]));
    }

    [Fact]
    public void NativeStatusesMapToStableCodes()
    {
        Assert.Equal("NativeFailure", KTX2Loader.Failure(new AssetFailure(7, string.Empty), "x").Code);
        Assert.Equal("Limit", KTX2Loader.Failure(new AssetFailure(5, string.Empty), "x").Code);
        var pointer = KTX2Loader.Failure(new AssetFailure(3, "{\"pointer\":\"/dfd\",\"resource\":-1}"), "x");
        Assert.Equal("/dfd", pointer.Pointer);
        Assert.Equal(string.Empty, KTX2Loader.Failure(new AssetFailure(3, "{\"pointer\":\""), "x").Pointer);
    }
}
