using System.Buffers.Binary;
using System.Text;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-3 K12 / §11: a KHR_texture_basisu image of a model read from a re-openable source (asset:// or
/// http) gets a recipe. After construction its document section leaves CPU memory, an uploaded chain keeps 0 B, and a
/// purge re-reads only the image's byte range (GLB BIN chunk or sidecar) with the same length and hash, or fails closed.
/// Data URIs and sections an ordinary image still reads keep the document.
/// </summary>
public sealed class Ktx2GltfRecipeTests
{
    private static byte[] Astc(byte red = 201) => Ktx2Fixture.Solid(Ktx2Fixture.Astc, 256, 256, 9, red, 65, 33).Bytes();

    private static readonly byte[] Png = SceneTests.Fixture("transparent.png");

    private const string Head = """
        "asset":{"version":"2.0"},"extensionsUsed":["KHR_texture_basisu"],"extensionsRequired":["KHR_texture_basisu"],
        "textures":[{"extensions":{"KHR_texture_basisu":{"source":0}}}TEXTURES],
        "materials":[{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}MATERIAL}]
        """;

    /// <summary>A GLB whose BIN holds 8 bytes of padding, the KTX2 image and optionally a PNG used as an ordinary texture.</summary>
    internal static byte[] Glb(byte[] ktx2, bool png = false)
    {
        int pngAt = 8 + Align(ktx2.Length);
        int length = png ? pngAt + Png.Length : 8 + ktx2.Length;
        string views = $$"""{"buffer":0,"byteOffset":8,"byteLength":{{ktx2.Length}}}""" +
            (png ? $$""",{"buffer":0,"byteOffset":{{pngAt}},"byteLength":{{Png.Length}}}""" : string.Empty);
        string images = png
            ? """{"bufferView":0,"mimeType":"image/ktx2"},{"bufferView":1,"mimeType":"image/png"}"""
            : """{"bufferView":0,"mimeType":"image/ktx2"}""";
        string json = "{" + Head.Replace("TEXTURES", png ? """,{"source":1}""" : string.Empty, StringComparison.Ordinal)
            .Replace("MATERIAL", png ? ""","normalTexture":{"index":1}""" : string.Empty, StringComparison.Ordinal) +
            $$""","buffers":[{"byteLength":{{length}}}],"bufferViews":[{{views}}],"images":[{{images}}]}""";
        byte[] bin = new byte[Align(length)];
        bin.AsSpan(0, 8).Fill(0xEE);
        ktx2.CopyTo(bin, 8);
        if (png) Png.CopyTo(bin, pngAt);
        byte[] text = Encoding.UTF8.GetBytes(json);
        int textLength = Align(text.Length);
        byte[] file = new byte[12 + 8 + textLength + 8 + bin.Length];
        var span = file.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0x46546C67);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], (uint)file.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)textLength);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 0x4E4F534A);
        span.Slice(20, textLength).Fill((byte)' ');
        text.CopyTo(span[20..]);
        int at = 20 + textLength;
        BinaryPrimitives.WriteUInt32LittleEndian(span[at..], (uint)bin.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 4)..], 0x004E4942);
        bin.CopyTo(span[(at + 8)..]);
        return file;
    }

    private static string Sidecar(string uri) => "{" + Head.Replace("TEXTURES", string.Empty, StringComparison.Ordinal)
        .Replace("MATERIAL", string.Empty, StringComparison.Ordinal) + $$""","images":[{"uri":"{{uri}}","mimeType":"image/ktx2"}]}""";

    /// <summary>A .gltf whose image is a view at byte 8 of the buffer <paramref name="uri"/> (a sidecar .bin or a data URI).</summary>
    private static string BufferView(string uri, int bytes, int image) => "{" + Head.Replace("TEXTURES", string.Empty, StringComparison.Ordinal)
        .Replace("MATERIAL", string.Empty, StringComparison.Ordinal) +
        $$""","buffers":[{"uri":"{{uri}}","byteLength":{{bytes}}}],"bufferViews":[{"buffer":0,"byteOffset":8,"byteLength":{{image}}}],"images":[{"bufferView":0,"mimeType":"image/ktx2"}]}""";

    private static byte[] Padded(byte[] ktx2)
    {
        byte[] bin = new byte[8 + ktx2.Length];
        bin.AsSpan(0, 8).Fill(0xEE);
        ktx2.CopyTo(bin, 8);
        return bin;
    }

    private static int Align(int value) => (value + 3) & ~3;

    private static (GltfAsset Asset, CompressedChain Chain) Load(DocumentTests.Loop loop, Ktx2Tests.Store store, string model)
    {
        var gltf = new GLTFLoader(store.Open, loop.Manager);
        gltf.SetKTX2Loader(new KTX2Loader(store.Open, loop.Manager));
        var task = gltf.LoadAsync("asset://Demo/models/" + model);
        loop.Wait(() => task.IsCompleted);
        GltfAsset asset = task.GetAwaiter().GetResult();
        var map = Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map);
        return (asset, map.Source.Compressed!);
    }

    [Theory]
    [InlineData("m.glb")]
    [InlineData("m.gltf")]
    [InlineData("bin.gltf")]
    public void RecipeImagesLeaveCpuMemoryAndReopenTheSameBytes(string model)
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        byte[] ktx2 = Astc();
        store.Files["models/m.glb"] = Glb(ktx2);
        store.Files["models/m.gltf"] = Encoding.UTF8.GetBytes(Sidecar("tex/albedo.ktx2"));
        store.Files["models/tex/albedo.ktx2"] = ktx2;
        store.Files["models/bin.gltf"] = Encoding.UTF8.GetBytes(BufferView("data/m.bin", 8 + ktx2.Length, ktx2.Length));
        store.Files["models/data/m.bin"] = Padded(ktx2);
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        (GltfAsset asset, CompressedChain chain) = Load(loop, store, model);
        Assert.IsType<GltfKtx2Recipe>(chain.Origin);
        byte[] before = chain.Data!.ToArray();

        // Uploaded: the chain's copy goes, and the document section went after construction (K12, §11).
        chain.Uploaded(chain.Generation);
        long after = AssetWorker.Retained.Used - retained;
        Assert.Equal((0L, (ChainBytes?)null), (chain.Charged, chain.Data));
        Assert.InRange(after, 0, 32 << 10);
        Assert.True(after < ktx2.Length / 2, $"retained {after} B after upload");

        // A purge re-reads only the image's range from the model or sidecar file (a GLB also reads its two chunk
        // headers once), never the whole file; a second purge reads exactly the image again.
        long read = store.BytesRead;
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal(CompressedTextureFallback.None, chain.Fallback);
        Assert.Equal(before, chain.Data!.ToArray());
        Assert.InRange(store.BytesRead - read, ktx2.Length, ktx2.Length + 28);
        chain.Uploaded(chain.Generation);
        read = store.BytesRead;
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal(before, chain.Data!.ToArray());
        Assert.Equal(ktx2.Length, store.BytesRead - read);

        // A source whose bytes changed fails closed instead of drawing another image.
        chain.Uploaded(chain.Generation);
        byte[] changed = Astc(red: 7);
        store.Files["models/m.glb"] = Glb(changed);
        store.Files["models/tex/albedo.ktx2"] = changed;
        store.Files["models/data/m.bin"] = Padded(changed);
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal((CompressedTextureFallback.ReopenFailed, (ChainBytes?)null), (chain.Fallback, chain.Data));

        asset.Dispose();
        loop.Wait(() => !loop.HasPendingPost);
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);
    }

    [Fact]
    public void AReopenInFlightWhenTheAssetGoesReturnsEveryCharge()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        store.Files["models/m.glb"] = Glb(Astc());
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        (GltfAsset asset, CompressedChain chain) = Load(loop, store, "m.glb");
        chain.Uploaded(chain.Generation);
        Assert.True(chain.RequestReopen(null));
        asset.Dispose();
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal((0L, (ChainBytes?)null), (chain.Charged, chain.Data));
        Assert.Equal(retained, AssetWorker.Retained.Used);
        Assert.Equal(assets, F3Admission.Assets.Used);
    }

    [Fact]
    public void DataUrisAndSectionsAnOrdinaryImageReadsKeepTheDocument()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        byte[] ktx2 = Astc();
        store.Files["models/data.gltf"] = Encoding.UTF8.GetBytes(Sidecar("data:image/ktx2;base64," + Convert.ToBase64String(ktx2)));
        store.Files["models/mixed.glb"] = Glb(ktx2, png: true);
        byte[] bin = Padded(ktx2);
        store.Files["models/buffer.gltf"] = Encoding.UTF8.GetBytes(
            BufferView("data:application/octet-stream;base64," + Convert.ToBase64String(bin), bin.Length, ktx2.Length));
        long retained = AssetWorker.Retained.Used;

        // A data URI has no source to read again: the document serves the re-open.
        (GltfAsset data, CompressedChain inline) = Load(loop, store, "data.gltf");
        Assert.IsType<GltfKtx2Origin>(inline.Origin);
        inline.Uploaded(inline.Generation);
        Assert.True(AssetWorker.Retained.Used - retained >= ktx2.Length);
        Assert.True(inline.RequestReopen(null));
        loop.Wait(() => !inline.Reopening && !loop.HasPendingPost);
        Assert.Equal(CompressedTextureFallback.None, inline.Fallback);
        data.Dispose();
        Assert.Equal(retained, AssetWorker.Retained.Used);

        // The same holds for an image in a data-URI buffer.
        (GltfAsset buffer, CompressedChain view) = Load(loop, store, "buffer.gltf");
        Assert.IsType<GltfKtx2Origin>(view.Origin);
        view.Uploaded(view.Generation);
        Assert.True(AssetWorker.Retained.Used - retained >= ktx2.Length);
        buffer.Dispose();
        Assert.Equal(retained, AssetWorker.Retained.Used);

        // The BIN also holds an ordinary PNG whose origin re-decodes from it: the section stays (the PNG's staged
        // pixels hold the transient grant until a renderer uploads them, so no re-open is exercised here).
        (GltfAsset mixed, CompressedChain chain) = Load(loop, store, "mixed.glb");
        try
        {
            Assert.IsType<GltfKtx2Recipe>(chain.Origin);
            chain.Uploaded(chain.Generation);
            Assert.True(AssetWorker.Retained.Used - retained >= ktx2.Length);
        }
        finally
        {
            mixed.Dispose();
        }

        loop.Wait(() => !loop.HasPendingPost);
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Fact]
    public void GlbHeaderParsingRejectsEveryMalformedContainer()
    {
        byte[] glb = Glb(Astc());
        long chunk = GltfKtx2Recipe.Header(glb.AsSpan(0, 20));
        Assert.Equal(0x004E4942u, BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan((int)chunk + 4)));
        Assert.Equal(-1, GltfKtx2Recipe.Header(glb.AsSpan(0, 19)));
        foreach (int at in new[] { 0, 4, 16 })
        {
            byte[] bad = glb.ToArray();
            bad[at] ^= 0xFF;
            Assert.Equal(-1, GltfKtx2Recipe.Header(bad.AsSpan(0, 20)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChangedContainerOrSidecarLengthFailsClosed(bool glb)
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        byte[] ktx2 = Astc();
        store.Files["models/m.glb"] = Glb(ktx2);
        store.Files["models/m.gltf"] = Encoding.UTF8.GetBytes(Sidecar("tex/albedo.ktx2"));
        store.Files["models/tex/albedo.ktx2"] = ktx2;
        (GltfAsset asset, CompressedChain chain) = Load(loop, store, glb ? "m.glb" : "m.gltf");
        using (asset)
        {
            chain.Uploaded(chain.Generation);
            if (glb)
            {
                // The BIN chunk shrank below the image's range.
                byte[] cut = Glb(ktx2);
                long at = GltfKtx2Recipe.Header(cut.AsSpan(0, 20));
                BinaryPrimitives.WriteUInt32LittleEndian(cut.AsSpan((int)at), 16);
                store.Files["models/m.glb"] = cut;
            }
            else
            {
                // The same image with trailing bytes is another file.
                store.Files["models/tex/albedo.ktx2"] = [.. ktx2, 0, 0, 0, 0];
            }

            Assert.True(chain.RequestReopen(null));
            loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
            Assert.Equal((CompressedTextureFallback.ReopenFailed, (ChainBytes?)null), (chain.Fallback, chain.Data));
        }
    }

    [Theory]
    [InlineData("m.glb")]
    [InlineData("bin.gltf")]
    [InlineData("m.gltf")]
    public void ForwardOnlyAssetsSkipToTheRange(string model)
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        byte[] ktx2 = Astc();
        store.Files["models/m.glb"] = Glb(ktx2);
        store.Files["models/m.gltf"] = Encoding.UTF8.GetBytes(Sidecar("tex/albedo.ktx2"));
        store.Files["models/tex/albedo.ktx2"] = ktx2;
        store.Files["models/bin.gltf"] = Encoding.UTF8.GetBytes(BufferView("data/m.bin", 8 + ktx2.Length, ktx2.Length));
        store.Files["models/data/m.bin"] = Padded(ktx2);
        (GltfAsset asset, CompressedChain chain) = Load(loop, store, model);
        using (asset)
        {
            byte[] before = chain.Data!.ToArray();
            chain.Uploaded(chain.Generation);
            store.ForwardOnly = true;
            Assert.True(chain.RequestReopen(null));
            loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
            Assert.Equal(CompressedTextureFallback.None, chain.Fallback);
            Assert.Equal(before, chain.Data!.ToArray());
        }
    }

    [Fact]
    public void AnAdmissionLimitDefersTheReopenInsteadOfFailingIt()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        store.Files["models/m.glb"] = Glb(Astc());
        (GltfAsset asset, CompressedChain chain) = Load(loop, store, "m.glb");
        using (asset)
        {
            byte[] before = chain.Data!.ToArray();
            chain.Uploaded(chain.Generation);
            // Another job holds the whole transient partition: the worker cannot get its grant.
            long held = AssetWorker.Transient.Limit - AssetWorker.Transient.Used;
            Assert.True(AssetWorker.Transient.TryReserve(held));
            try
            {
                Assert.True(chain.RequestReopen(null));
                loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
                Assert.Equal((1, CompressedTextureFallback.None, (ChainBytes?)null), (chain.Deferrals, chain.Fallback, chain.Data));
                // Within the retry delay nothing is asked again (no busy loop); no frame was requested.
                if (Environment.TickCount64 < chain.RetryAt) Assert.False(chain.RequestReopen(null));
            }
            finally
            {
                AssetWorker.Transient.Release(held);
            }

            chain.RetryNow();
            Assert.True(chain.RequestReopen(null));
            loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
            Assert.Equal(CompressedTextureFallback.None, chain.Fallback);
            Assert.Equal(before, chain.Data!.ToArray());
        }
    }

    [Fact]
    public async Task ShutdownDuringAReopenFailsItAndReturnsEveryCharge()
    {
        using var loop = new DocumentTests.Loop();
        using var shutdown = new CancellationTokenSource();
        var manager = loop.NewManager(shutdown.Token);
        var store = new Ktx2Tests.Store();
        store.Files["models/m.glb"] = Glb(Astc());
        long retained = AssetWorker.Retained.Used;
        using var gate = new ManualResetEventSlim(false);
        var gltf = new GLTFLoader((package, path) =>
        {
            Stream? stream = store.Open(package, path);
            if (store.Opens > 1 && !gate.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return stream;
        }, manager);
        gltf.SetKTX2Loader(new KTX2Loader(store.Open, manager));
        var task = gltf.LoadAsync("asset://Demo/models/m.glb");
        loop.Wait(() => task.IsCompleted);
        using GltfAsset asset = await task;
        CompressedChain chain = Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map).Source.Compressed!;
        chain.Uploaded(chain.Generation);
        Assert.True(chain.RequestReopen(null));
        shutdown.Cancel();
        gate.Set();
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        Assert.Equal((CompressedTextureFallback.ReopenFailed, (ChainBytes?)null, 0L), (chain.Fallback, chain.Data, chain.Charged));
        asset.Dispose();
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    private static GltfDocument Parse(DocumentTests.Loop loop, GLTFLoader loader, string path)
    {
        var task = loader.ParseAsync("asset://Demo/models/" + path);
        loop.Wait(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void ReleasingASectionTwiceOrDuringTheLastDisposeFreesItOnce()
    {
        using var loop = new DocumentTests.Loop();
        var store = new Ktx2Tests.Store();
        store.Files["models/m.glb"] = Glb(Astc(), png: true);
        long retained = AssetWorker.Retained.Used;
        long assets = F3Admission.Assets.Used;
        var gltf = new GLTFLoader(store.Open, loop.Manager);
        for (int round = 0; round < 64; round++)
        {
            GltfDocument document = Parse(loop, gltf, "m.glb");
            GltfDocument share = document.Share();
            GltfRange[] images = document.Layout.Images;
            // Two releases of the same sections race the last-but-one Dispose; then the last Dispose and a late
            // release follow. Every section is freed once and every reservation returns.
            Parallel.Invoke(
                () => { foreach (GltfRange image in images) share.ReleaseSection(image.Section); },
                () => { foreach (GltfRange image in images) share.ReleaseSection(image.Section); },
                document.Dispose);
            share.Dispose();
            share.ReleaseSection(images[0].Section);
            Assert.Equal(retained, AssetWorker.Retained.Used);
            Assert.Equal(assets, F3Admission.Assets.Used);
        }
    }

    /// <summary>Serves files over fake HTTP; honours, ignores or answers a Range request with the wrong range.</summary>
    private sealed class RangeHandler(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        internal enum Mode { Honour, Ignore, Wrong }

        internal Mode Ranges { get; set; }
        internal long Served { get; private set; }
        internal int RangeRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!files.TryGetValue(request.RequestUri!.AbsolutePath.TrimStart('/'), out byte[]? file))
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { RequestMessage = request });
            byte[] body = file;
            var status = System.Net.HttpStatusCode.OK;
            System.Net.Http.Headers.ContentRangeHeaderValue? range = null;
            if (request.Headers.Range is { } asked && Ranges != Mode.Ignore)
            {
                RangeRequests++;
                var item = asked.Ranges.Single();
                long from = item.From!.Value, to = item.To!.Value;
                body = file[(int)from..(int)(to + 1)];
                status = System.Net.HttpStatusCode.PartialContent;
                range = Ranges == Mode.Wrong
                    ? new System.Net.Http.Headers.ContentRangeHeaderValue(from + 1, to + 1, file.Length)
                    : new System.Net.Http.Headers.ContentRangeHeaderValue(from, to, file.Length);
            }

            Served += body.Length;
            var content = new ByteArrayContent(body);
            if (range is not null) content.Headers.ContentRange = range;
            return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request, Content = content });
        }
    }

    private static GltfAsset LoadHttp(DocumentTests.Loop loop, HttpClient http, string model)
    {
        var gltf = new GLTFLoader((_, _) => null, loop.Manager, http);
        gltf.SetKTX2Loader(new KTX2Loader((_, _) => null, loop.Manager, http));
        var task = gltf.LoadAsync("https://example.test/models/" + model);
        loop.Wait(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData("m.glb", 0)]
    [InlineData("m.glb", 1)]
    [InlineData("m.glb", 2)]
    [InlineData("bin.gltf", 0)]
    [InlineData("bin.gltf", 1)]
    [InlineData("m.gltf", 0)]
    public void HttpReopensAskForTheImageRange(string model, int mode)
    {
        using var loop = new DocumentTests.Loop();
        byte[] ktx2 = Astc();
        var files = new Dictionary<string, byte[]>
        {
            ["models/m.glb"] = Glb(ktx2),
            ["models/m.gltf"] = Encoding.UTF8.GetBytes(Sidecar("tex/albedo.ktx2")),
            ["models/tex/albedo.ktx2"] = ktx2,
            ["models/bin.gltf"] = Encoding.UTF8.GetBytes(BufferView("data/m.bin", 8 + ktx2.Length, ktx2.Length)),
            ["models/data/m.bin"] = Padded(ktx2),
        };
        using var handler = new RangeHandler(files);
        using var http = new HttpClient(handler);
        using GltfAsset asset = LoadHttp(loop, http, model);
        CompressedChain chain = Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map).Source.Compressed!;
        Assert.IsType<GltfKtx2Recipe>(chain.Origin);
        byte[] before = chain.Data!.ToArray();
        chain.Uploaded(chain.Generation);
        handler.Ranges = (RangeHandler.Mode)mode;
        long served = handler.Served;
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening && !loop.HasPendingPost);
        if (handler.Ranges == RangeHandler.Mode.Wrong)
        {
            Assert.Equal(CompressedTextureFallback.ReopenFailed, chain.Fallback);
            return;
        }

        Assert.Equal(CompressedTextureFallback.None, chain.Fallback);
        Assert.Equal(before, chain.Data!.ToArray());
        // A server that honours ranges sends only the image (and a GLB's chunk headers); a sidecar KTX2 is the whole file.
        if (handler.Ranges == RangeHandler.Mode.Honour)
        {
            Assert.InRange(handler.Served - served, ktx2.Length, ktx2.Length + 28);
            Assert.True(model == "m.gltf" ? handler.RangeRequests == 0 : handler.RangeRequests > 0);
        }
    }
}
