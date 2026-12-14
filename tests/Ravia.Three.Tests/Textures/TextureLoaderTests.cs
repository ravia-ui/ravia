using System.Runtime.CompilerServices;
using Ravia.Three.Interop;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Textures;

/// <summary>
/// Must-fail #3 (plan m10b F2b D7/D9): <see cref="TextureLoader"/> sources, UI-thread application, failures, and the
/// decoded-image lifetime rules (<see cref="DecodedImageHandle.Live"/> returns to 0 on every exit).
/// </summary>
public sealed class TextureLoaderTests
{
    private static readonly string Dir = Path.Combine(GoldenScenes.Directory, "textures");

    private const string Svg = "<svg xmlns='http://www.w3.org/2000/svg' width='16' height='8'><rect width='16' height='8' fill='#ff0000'/></svg>";

    private static ImageSource Grid => ImageSource.FromFile(Path.Combine(Dir, "uv_grid.png"));

    public static TheoryData<string> Kinds => new() { "embedded", "file", "memory", "svg" };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Sources_DecodeOffThread_AndApplyOnTheLoadingThread(string kind)
    {
        ResetDecodes();
        ImageSource source = kind switch
        {
            "embedded" => ImageSource.FromEmbedded(typeof(TextureLoaderTests).Assembly, "textures/uv_grid.png"),
            "file" => Grid,
            "memory" => ImageSource.FromBytes("grid", File.ReadAllBytes(Path.Combine(Dir, "uv_grid.png"))),
            _ => ImageSource.FromSvgMarkup("red", Svg),
        };
        int uiThread = Environment.CurrentManagedThreadId;
        int loadThread = -1;
        var loader = new TextureLoader();
        Texture texture = loader.Load(source, t => loadThread = Environment.CurrentManagedThreadId);
        Assert.Equal(TextureLoadState.Loading, texture.Source.LoadState);
        Assert.Null(texture.Image);
        int versionBefore = texture.Version;
        DecodeWait.Settled(texture);

        Assert.Equal(TextureLoadState.Ready, texture.Source.LoadState);
        Assert.Equal(uiThread, loadThread);
        Assert.NotEqual(-1, texture.Source.DecodeThread);
        Assert.NotEqual(uiThread, texture.Source.DecodeThread); // decoded on a worker
        Assert.True(texture.Version > versionBefore);
        (int w, int h) = kind == "svg" ? (16, 8) : (256, 256);
        Assert.Equal((w, h), (texture.Image!.Width, texture.Image.Height));
        Assert.Equal((w, h), (texture.Image.NaturalWidth, texture.Image.NaturalHeight));
        Assert.Null(texture.Image.Data);
        Assert.NotNull(texture.Source.DecodedImage);
        Assert.Equal(1, DecodedImageHandle.Live);
        Assert.Equal(ColorSpace.NoColorSpace, texture.ColorSpace);
        Assert.True(texture.FlipY);
        texture.Dispose();
        ResetDecodes();
    }

    [Fact]
    public void SynchronizationContext_AppliesThroughThePost()
    {
        ResetDecodes();
        SynchronizationContext? previous = SynchronizationContext.Current;
        var context = new QueueContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            Texture loaded = new TextureLoader().Load(Grid);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (loaded.Source.LoadState != TextureLoadState.Ready && watch.ElapsedMilliseconds < 20_000)
            {
                context.Pump();
                Thread.Sleep(1);
            }

            Assert.Equal(TextureLoadState.Ready, loaded.Source.LoadState);
            Assert.True(context.Posted >= 1);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        ResetDecodes();
    }

    [Fact]
    public void BlockedGate_DrainsThroughTheLoadingContext_OnlyOnTheLoadingThread()
    {
        ResetDecodes();
        long cap = DecodeScheduler.PendingBytesCap;
        SynchronizationContext? previous = SynchronizationContext.Current;
        var context = new QueueContext();
        SynchronizationContext.SetSynchronizationContext(context);
        var textures = new List<Texture>();
        try
        {
            DecodeScheduler.PendingBytesCap = -1; // the pending-bytes gate blocks every decode
            textures.Add(new TextureLoader().Load(Grid));
            Assert.True(DecodeScheduler.PumpRequested);
            Assert.Equal(1, DecodeScheduler.Queued);

            // The context runs its callbacks on another thread: no drain (UI-thread work) there, the request waits.
            var worker = new Thread(context.Pump);
            worker.Start();
            worker.Join();
            Assert.True(context.Posted >= 1);
            Assert.True(DecodeScheduler.PumpRequested);

            // On the loading thread the posted callback drains.
            textures.Add(new TextureLoader().Load(ImageSource.FromFile(Path.Combine(Dir, "orm.png"))));
            context.Pump();
            Assert.False(DecodeScheduler.PumpRequested);
            Assert.Equal(2, DecodeScheduler.Queued);
        }
        finally
        {
            DecodeScheduler.PendingBytesCap = cap;
            DecodeWait.Until(() =>
            {
                DecodeScheduler.OnRender(); // what every render does: starts the queued decodes now that the gate is open
                context.Pump();
                return textures.TrueForAll(t => t.Source.LoadState is TextureLoadState.Ready or TextureLoadState.Failed);
            });
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.All(textures, t => Assert.Equal(TextureLoadState.Ready, t.Source.LoadState));
        ResetDecodes();
    }

    [Fact]
    public async Task LoadAsync_CompletesWithTheDecodedTexture()
    {
        ResetDecodes();
        var loader = new TextureLoader();
        Task<Texture> task = loader.LoadAsync(Grid);
        DecodeWait.Until(() => task.IsCompleted);
        Texture texture = await task;
        Assert.Equal(256, texture.Image!.Width);
        Task<Texture> byString = loader.LoadAsync(Path.Combine(Dir, "orm.png"));
        DecodeWait.Until(() => byString.IsCompleted);
        Assert.Equal(256, (await byString).Width);
        ResetDecodes();
    }

    [Fact]
    public async Task CorruptBytes_FaultTheTask_CallOnError_AndRenderTheDefault()
    {
        ResetDecodes();
        var loader = new TextureLoader();
        var corrupt = ImageSource.FromBytes("corrupt", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        Task<Texture> task = loader.LoadAsync(corrupt);
        DecodeWait.Until(() => task.IsCompleted);
        _ = await Assert.ThrowsAsync<InvalidDataException>(() => task);

        Exception? error = null;
        Texture texture = loader.Load(ImageSource.FromBytes("corrupt2", new byte[] { 9, 9, 9, 9 }), onError: e => error = e);
        DecodeWait.Settled(texture);
        Assert.Equal(TextureLoadState.Failed, texture.Source.LoadState);
        Assert.IsType<InvalidDataException>(error);
        Assert.Same(error, texture.Source.LoadError);

        using var rig = new ThreeTestRig(16, 16);
        var scene = new Scene();
        scene.Add(new Mesh(new PlaneGeometry(4, 4), new MeshBasicMaterial { Map = texture, Color = new Color(0, 1, 0) }));
        var camera = new PerspectiveCamera(50, 1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        rig.RenderWarm(scene, camera);
        byte[] centre = rig.Centre;
        Assert.True(centre[1] > 200 && centre[0] < 30 && centre[2] < 30, $"{centre[0]},{centre[1]},{centre[2]}");
        Assert.Equal(0, DecodedImageHandle.Live);
        Assert.Equal(TextureLoadState.Failed, texture.Source.LoadState);
    }

    [Fact]
    public void Uri_WithoutFetcher_Fails_WithFetcher_Loads()
    {
        ResetDecodes();
        Exception? error = null;
        Texture failed = new TextureLoader().Load(ImageSource.FromUri("https://example.invalid/a.png"), onError: e => error = e);
        DecodeWait.Settled(failed);
        Assert.IsType<InvalidOperationException>(error);

        var fetcher = new FileFetcher(Path.Combine(Dir, "uv_grid.png"));
        Texture fetched = new TextureLoader(fetcher).Load("https://example.invalid/b.png");
        DecodeWait.Settled(fetched);
        Assert.Equal(TextureLoadState.Ready, fetched.Source.LoadState);
        Assert.Equal(1, fetcher.Calls);

        Texture missing = new TextureLoader().Load(ImageSource.FromFile(Path.Combine(Dir, "missing.png")));
        DecodeWait.Settled(missing);
        Assert.IsType<FileNotFoundException>(missing.Source.LoadError);
        ResetDecodes();
    }

    [Fact]
    public void UnsupportedSourcesAndStrings_Throw()
    {
        var loader = new TextureLoader();
        ArgumentException asset = Assert.Throws<ArgumentException>(() => loader.Load("asset://textures/uv_grid.png"));
        Assert.Contains("ImageSource.FromEmbedded", asset.Message, StringComparison.Ordinal);
        _ = Assert.Throws<ArgumentException>(() => loader.Load(ImageSource.FromHandle(new ImageHandle(1, 1))));
        _ = Assert.Throws<ArgumentException>(() => loader.Load(ImageSource.None));
        _ = Assert.Throws<ArgumentException>(() => loader.Load("relative/path.png"));
        _ = Assert.Throws<ArgumentException>(() => { _ = loader.LoadAsync(ImageSource.None); });
        _ = Assert.Throws<ArgumentException>(() => loader.Load(" "));
    }

    [Fact]
    public void Path_PrefixesRelativeLocations()
    {
        ResetDecodes();
        var loader = new TextureLoader();
        Assert.Same(loader, loader.SetPath(Dir));
        Texture texture = loader.Load("uv_grid.png");
        Assert.Equal(ImageSourceKind.File, texture.Source.Origin!.Value.Kind);
        Assert.Equal(Path.Combine(Dir, "uv_grid.png"), texture.Source.Origin.Value.Location);
        loader.Path = "https://example.invalid/assets/";
        _ = Assert.Throws<ArgumentException>(() => new TextureLoader { Path = string.Empty }.Load("x.png"));
        Assert.Equal("https://example.invalid/assets/x.png", ResolveThroughLoader(loader, "x.png"));
        DecodeWait.Settled(texture);
        ResetDecodes();
    }

    [Fact]
    public void RelativePath_IsCombinedOnce_AndReadAsAFile()
    {
        // A relative base path used to recurse forever (StackOverflow): Path + url is still relative.
        ResetDecodes();
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, Dir);
        Assert.False(Path.IsPathRooted(relative));
        var loader = new TextureLoader();
        _ = loader.SetPath(relative + "/");
        Texture texture = loader.Load("uv_grid.png");
        Assert.Equal(ImageSourceKind.File, texture.Source.Origin!.Value.Kind);
        Assert.Equal(relative + "/uv_grid.png", texture.Source.Origin.Value.Location);
        DecodeWait.Settled(texture);
        Assert.Equal(TextureLoadState.Ready, texture.Source.LoadState);
        _ = Assert.Throws<ArgumentException>(() => new TextureLoader { Path = "assets" }.Load("asset://x.png"));
        texture.Dispose();
        ResetDecodes();
    }

    [Fact]
    public void Cancellation_FreesTheDecodedImage()
    {
        ResetDecodes();
        using var cts = new CancellationTokenSource();
        Task<Texture> task = new TextureLoader().LoadAsync(Grid, cts.Token);
        cts.Cancel();
        DecodeWait.Until(() => task.IsCompleted);
        Assert.True(task.IsCanceled);
        DecodeWait.Idle();
        Assert.Equal(0, DecodedImageHandle.Live);
    }

    [Fact]
    public void Cancellation_WhileQueued_CancelsAtOnce_AndAPreCancelledTokenNeverQueues()
    {
        ResetDecodes();
        var gate = new TaskCompletionSource();
        var blocked = new TextureLoader(new BlockingFetcher(gate.Task, Path.Combine(Dir, "uv_grid.png")));
        Texture[] running = [blocked.Load("https://example.test/a.png"), blocked.Load("https://example.test/b.png")]; // fill every decode slot
        Assert.Equal(DecodeScheduler.MaxInFlight, running.Length);

        using var cts = new CancellationTokenSource();
        Task<Texture> queued = new TextureLoader().LoadAsync(Grid, cts.Token);
        Assert.False(queued.IsCompleted);
        cts.Cancel();
        Assert.True(queued.IsCanceled); // removed from the queue, not cancelled when a slot frees

        Task<Texture> preCancelled = new TextureLoader().LoadAsync(Grid, new CancellationToken(canceled: true));
        Assert.True(preCancelled.IsCanceled);

        gate.SetResult();
        DecodeWait.Settled(running);
        DecodeWait.Idle();
        foreach (Texture texture in running)
        {
            texture.Dispose();
        }

        ResetDecodes();
        Assert.Equal(0, DecodedImageHandle.Live);
    }

    [Fact]
    public void ReleasedCallbackException_IsDropped()
    {
        // ReleaseHandle also runs on the finalizer thread, where an escaping exception would end the process.
        ResetDecodes();
        Texture texture = LoadSettled(Grid);
        Action? saved = DecodedImageHandle.Released;
        DecodedImageHandle.Released = static () => throw new InvalidOperationException("subscriber");
        try
        {
            texture.Source.DecodedImage!.Dispose();
        }
        finally
        {
            DecodedImageHandle.Released = saved;
        }

        Assert.Equal(0, DecodedImageHandle.Live);
        texture.Dispose();
        ResetDecodes();
    }

    [Fact]
    public void SourceCollection_ReleasesTheHandle()
    {
        ResetDecodes();
        LoadAndForget();
        Assert.Equal(1, DecodedImageHandle.Live);
        ResetDecodes();
        Assert.Equal(0, DecodedImageHandle.Live);
    }

    [Fact]
    public void RendererDisposal_ReleasesAClaimedHandle()
    {
        ResetDecodes();
        Texture texture = LoadSettled(Grid);
        var rig = new ThreeTestRig(16, 16);
        (Scene scene, Camera camera) = TexturedScene(texture);
        rig.Renderer.SetAnimationLoop(_ => rig.Renderer.Render(scene, camera));
        _ = rig.Harness.Controller.StepIfDirty();
        Assert.True(rig.Renderer.UploadsPending);
        Assert.Single(texture.Source.PendingRenderers!);
        rig.Dispose();
        Assert.Equal(0, DecodedImageHandle.Live);
        Assert.Equal(TextureLoadState.Unloaded, texture.Source.LoadState);
    }

    [Fact]
    public void UndrawnTexture_IsFreedAfter120Renders()
    {
        ResetDecodes();
        Texture texture = LoadSettled(Grid);
        Assert.Equal(1, DecodedImageHandle.Live);
        using var rig = new ThreeTestRig(8, 8);
        var scene = new Scene();
        var camera = new PerspectiveCamera();
        for (int i = 0; i < TextureBudget.IdleRenders + 1; i++)
        {
            rig.Renderer.Render(scene, camera);
        }

        Assert.Equal(0, DecodedImageHandle.Live);
        Assert.Equal(TextureLoadState.Unloaded, texture.Source.LoadState);
        GC.KeepAlive(texture);
    }

    [Fact]
    public void UnclaimedHandle_IsFreedAtWarning()
    {
        ResetDecodes();
        Texture texture = LoadSettled(Grid);
        Assert.Equal(1, DecodedImageHandle.Live);
        TextureLifecycle.OnMemoryPressure(null, MemoryPressureLevel.Warning);
        Assert.Equal(0, DecodedImageHandle.Live);
        GC.KeepAlive(texture);
    }

    [Fact]
    public void Handle_KeptAcrossDeferredSubmit_SharedByTwoCanvases_FreedAfterBothUploaded()
    {
        ResetDecodes();
        Texture texture = LoadSettled(Grid);
        using var a = new ThreeTestRig(16, 16);
        using var b = new ThreeTestRig(16, 16);
        (Scene sceneA, Camera cameraA) = TexturedScene(texture);
        (Scene sceneB, Camera cameraB) = TexturedScene(texture);
        a.Renderer.SetAnimationLoop(_ => a.Renderer.Render(sceneA, cameraA));
        b.Renderer.SetAnimationLoop(_ => b.Renderer.Render(sceneB, cameraB));

        // First frames: no device cached yet → uploads deferred; both renderers claim the image.
        _ = a.Harness.Controller.StepIfDirty();
        _ = b.Harness.Controller.StepIfDirty();
        Assert.True(a.Renderer.UploadsPending);
        Assert.Equal(2, texture.Source.PendingRenderers!.Count);
        Assert.Equal(1, DecodedImageHandle.Live);

        a.Frame();
        Assert.Equal(1, a.Renderer.Info.Memory.Textures);
        Assert.Equal(1, DecodedImageHandle.Live);
        b.Frame();
        Assert.Equal(1, b.Renderer.Info.Memory.Textures);
        Assert.Equal(0, DecodedImageHandle.Live);
        Assert.Equal(TextureLoadState.Ready, texture.Source.LoadState);
        Assert.Null(texture.Source.DecodedImage);

        // Both GPU copies stand: more frames neither re-fetch nor re-upload.
        a.Frame();
        b.Frame();
        Assert.Equal(0, a.Renderer.Writer.TextureCount);
        Assert.True(DecodeScheduler.IsIdle);
    }

    [Fact]
    public void TwoWarmRenderers_SharingALoadedTexture_SettleWithoutReDecoding()
    {
        ResetDecodes();
        using var a = new ThreeTestRig(16, 16);
        using var b = new ThreeTestRig(16, 16);
        var materialA = new MeshBasicMaterial();
        var materialB = new MeshBasicMaterial();
        (Scene sceneA, Camera cameraA) = TexturedScene(null!);
        (Scene sceneB, Camera cameraB) = TexturedScene(null!);
        ((Mesh)sceneA.Children[0]).Material = materialA;
        ((Mesh)sceneB.Children[0]).Material = materialB;
        a.RenderWarm(sceneA, cameraA);
        b.RenderWarm(sceneB, cameraB);

        // Both renderers have a device: the first one to render uploads and frees the image, the second re-decodes it.
        // That re-decode holds the same pixels and must not invalidate the first renderer's copy.
        Texture texture = LoadSettled(Grid);
        materialA.Map = texture;
        materialB.Map = texture;
        for (int i = 0; i < 6; i++)
        {
            a.Frame();
            b.Frame();
            DecodeWait.Idle();
        }

        int textureRecords = 0;
        a.Renderer.TestBeforeSubmit = w => textureRecords += w.TextureCount;
        b.Renderer.TestBeforeSubmit = w => textureRecords += w.TextureCount;
        for (int i = 0; i < 10; i++)
        {
            a.Frame();
            b.Frame();
            Assert.True(DecodeScheduler.IsIdle, $"frame {i}: a decode is pending");
        }

        Assert.Equal(0, textureRecords);
        Assert.Equal((1, 1), (a.Renderer.Info.Memory.Textures, b.Renderer.Info.Memory.Textures));
        Assert.Equal(0, DecodedImageHandle.Live);
    }

    [Fact]
    public void AtMostTwoDecodes_RunAtOnce()
    {
        ResetDecodes();
        DecodeScheduler.ResetPeak();
        var loader = new TextureLoader();
        string[] files = ["uv_grid.png", "orm.png", "normal_bumps.png", "height_bumps.png", "ao_rings.png", "matcap_clay.png", "emissive_dots.png", "checker_alpha.png"];
        Texture[] textures = [.. files.Select(f => loader.Load(ImageSource.FromFile(Path.Combine(Dir, f))))];
        Assert.True(DecodeScheduler.InFlight <= DecodeScheduler.MaxInFlight);
        DecodeWait.Settled(textures);
        Assert.InRange(DecodeScheduler.PeakInFlight, 1, DecodeScheduler.MaxInFlight);
        Assert.All(textures, t => Assert.Equal(TextureLoadState.Ready, t.Source.LoadState));
        ResetDecodes();
    }

    [Fact]
    public void PendingBytesGate_FreesUnclaimedImagesBeforeDecoding()
    {
        ResetDecodes();
        long cap = DecodeScheduler.PendingBytesCap;
        try
        {
            Texture first = LoadSettled(Grid);
            DecodeScheduler.PendingBytesCap = 1; // any live image blocks the next decode
            Texture second = new TextureLoader().Load(ImageSource.FromFile(Path.Combine(Dir, "orm.png")));
            DecodeWait.Settled(second);
            Assert.Equal(TextureLoadState.Ready, second.Source.LoadState);
            Assert.Equal(TextureLoadState.Unloaded, first.Source.LoadState);
            Assert.Equal(1, DecodedImageHandle.Live);
        }
        finally
        {
            DecodeScheduler.PendingBytesCap = cap;
        }

        ResetDecodes();
    }

    [Fact]
    public void DecodedHandle_ExposesItsPixels()
    {
        ResetDecodes();
        Texture texture = LoadSettled(Grid);
        DecodedImageHandle handle = texture.Source.DecodedImage!;
        Assert.Equal(256L * 256 * 4, handle.ByteCount);
        Assert.True(handle.TryGetPixels(out ulong pointer, out ulong length));
        Assert.NotEqual(0UL, pointer);
        Assert.Equal((ulong)handle.ByteCount, length);
        Assert.Equal(handle.ByteCount, DecodedImageHandle.LiveBytes);
        ResetDecodes();
        GC.KeepAlive(texture);
    }

    /// <summary>Frees every decoded image left by earlier tests so <see cref="DecodedImageHandle.Live"/> starts at 0.</summary>
    internal static void ResetDecodes()
    {
        DecodeWait.Idle();
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        _ = DecodeScheduler.ReleaseUnclaimed();
        Assert.Equal(0, DecodedImageHandle.Live);
    }

    internal static Texture LoadSettled(ImageSource source)
    {
        Texture texture = new TextureLoader().Load(source);
        DecodeWait.Settled(texture);
        Assert.Equal(TextureLoadState.Ready, texture.Source.LoadState);
        return texture;
    }

    internal static (Scene Scene, Camera Camera) TexturedScene(Texture texture)
    {
        var scene = new Scene();
        scene.Add(new Mesh(new PlaneGeometry(4, 4), new MeshBasicMaterial { Map = texture }));
        var camera = new PerspectiveCamera(50, 1, 0.1f, 10);
        camera.Position.Set(0, 0, 2);
        return (scene, camera);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LoadAndForget() => _ = LoadSettled(Grid);

    private static string ResolveThroughLoader(TextureLoader loader, string url)
    {
        var fetcher = new FileFetcher(Path.Combine(Dir, "uv_grid.png"));
        var probe = new TextureLoader(fetcher) { Path = loader.Path };
        Texture texture = probe.Load(url);
        string location = texture.Source.Origin!.Value.Location!;
        DecodeWait.Settled(texture);
        return location;
    }

    private sealed class FileFetcher(string path) : IImageFetcher
    {
        public int Calls { get; private set; }

        public ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
        {
            Calls++;
            byte[] bytes = File.ReadAllBytes(path);
            var buffer = new UnmanagedByteBuffer(bytes.Length);
            _ = buffer.TryAppend(bytes, maxBytes);
            return ValueTask.FromResult<UnmanagedByteBuffer?>(buffer);
        }
    }

    private sealed class BlockingFetcher(Task gate, string path) : IImageFetcher
    {
        public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
        {
            await gate.ConfigureAwait(false);
            byte[] bytes = File.ReadAllBytes(path);
            var buffer = new UnmanagedByteBuffer(bytes.Length);
            _ = buffer.TryAppend(bytes, maxBytes);
            return buffer;
        }
    }

    /// <summary>A UI-thread context: posts are queued and run by <see cref="Pump"/> on the test thread.</summary>
    private sealed class QueueContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback, object?)> _queue = new();

        public int Posted { get; private set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            _queue.Enqueue((d, state));
        }

        public void Pump()
        {
            while (_queue.TryDequeue(out (SendOrPostCallback Callback, object? State) item))
            {
                Posted++;
                item.Callback(item.State);
            }
        }
    }
}
