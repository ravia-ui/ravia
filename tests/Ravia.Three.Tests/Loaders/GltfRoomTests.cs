using Ravia.Three.Addons.Components;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Rendering;
using Ravia.Three.Tests.Textures;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-4 D8: a model waits while other pixels take the room for its images, instead of failing. The rigs draw only
/// what a host would draw; frames that change nothing would free undrawn pixels too.
/// </summary>
public sealed class GltfRoomTests : IDisposable
{
    private readonly long _cap = DecodeScheduler.PendingBytesCap;
    private readonly int _patience = RoomPatience.Milliseconds;

    public GltfRoomTests() => TextureLoaderTests.ResetDecodes();

    public void Dispose()
    {
        DecodeScheduler.PendingBytesCap = _cap;
        RoomPatience.Milliseconds = _patience;
    }

    /// <summary>A triangle whose material draws the image <paramref name="uri"/>.</summary>
    internal static byte[] Textured(string uri, bool ktx2 = false) => System.Text.Encoding.UTF8.GetBytes("""
        {"asset":{"version":"2.0"},USED"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],
         "images":[{"uri":"URI"}],"textures":[TEXTURE],
         "accessors":[{"type":"VEC3","componentType":5126,"count":3,"min":[0,0,0],"max":[0,0,0]},
                      {"type":"VEC2","componentType":5126,"count":3}],
         "meshes":[{"primitives":[{"material":0,"attributes":{"POSITION":0,"TEXCOORD_0":1}}]}],
         "materials":[{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}]}
        """
        .Replace("USED", ktx2 ? "\"extensionsUsed\":[\"KHR_texture_basisu\"]," : "", StringComparison.Ordinal)
        .Replace("TEXTURE]", ktx2 ? """{"extensions":{"KHR_texture_basisu":{"source":0}}}]""" : """{"source":0}]""", StringComparison.Ordinal)
        .Replace("URI", uri, StringComparison.Ordinal));

    private static GltfFiles Models(int count)
    {
        var files = new GltfFiles();
        string image = "data:image/png;base64," + Convert.ToBase64String(SceneTests.Fixture("transparent.png"));
        for (int i = 0; i < count; i++) files.Files[$"t{i}.gltf"] = Textured(image);
        return files;
    }

    private static Func<int> CountStarts(GltfPage page, GltfFiles files)
    {
        int starts = 0;
        GltfCanvasLoader.For(page.Canvas!.State!, files.Open)!.Manager.Progress += progress => starts += progress.Stage == LoadStage.Started ? 1 : 0;
        return () => starts;
    }

    private static TextureSource Map(GltfAsset asset) => Assert.IsType<MeshStandardMaterial>(asset.Materials[0]).Map!.Source;

    /// <summary>
    /// Reading a file needs the memory that the pixels of a loaded model hold until they are drawn. The next model waits for
    /// it, also behind a model that is never drawn.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ModelsWithImagesWaitForEachOther(bool visible)
    {
        using GltfFiles files = Models(5);
        var page = new GltfPage { Src = "asset://Demo/t4.gltf", Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        WebGPURenderer renderer = page.Canvas!.State!.Renderer;
        Func<int> starts = CountStarts(page, files);
        page.WhenLoaded = asset =>
        {
            asset.Scene.Visible = visible;
            Assert.True(AssetWorker.Transient.Used > 0);
            page.Set(p => p.Many = [.. Enumerable.Range(0, 4).Select(i => $"asset://Demo/t{i}.gltf")]);
        };
        rig.Until(() => page.ManyModels.Count == 4 && rig.Canvas.IsIdle);
        Assert.Empty(page.ManyErrors);
        Assert.Equal(visible ? 5 : 4, renderer.Info.Memory.Textures);
        // Only free room starts a load, not the place that a refused load gives back: that would be a busy loop.
        Assert.InRange(starts(), 4, 40);
        if (!visible)
        {
            // Its pixels were dropped; they come back when it is shown.
            Assert.Null(Map(page.Models[0]).DecodedImage);
            page.Models[0].Scene.Visible = true;
            page.Canvas.State.Invalidate();
            rig.Until(() => renderer.Info.Memory.Textures == 5 && rig.Canvas.IsIdle);
        }

        Assert.Equal(0, renderer.Info.Render.Errors);
        rig.AssertClean();
    }

    /// <summary>A texture on the same page is fetched while the model loads.</summary>
    [MacOsGoldenTheory]
    [InlineData("uv_grid.png")]
    [InlineData("missing.png")]
    public void AModelWaitsForAnotherImageThatIsFetched(string image)
    {
        RoomPatience.Milliseconds = 60_000; // The end of the fetch wakes it, not the timer.
        using GltfFiles files = Models(1);
        using var gate = new GatedFetcher(Path.Combine(GoldenScenes.Directory, "textures", image));
        Texture texture = new TextureLoader(gate).Load(ImageSource.FromUri("https://example.invalid/grid.png"));
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        Func<int> starts = CountStarts(page, files);
        rig.Until(() => starts() == 1 && GltfLoadQueue.Count == 1);
        rig.Settle(100);
        Assert.Empty(page.Errors);
        Assert.True(page.Model!.IsLoading);
        Assert.True(rig.Canvas.IsIdle);
        Assert.Equal(1, starts());
        gate.Open();
        rig.Until(() => page.Models.Count == 1);
        Assert.Empty(page.Errors);
        texture.Dispose();
        rig.AssertClean();
    }

    /// <summary>A model whose pixels were dropped is shown again while the next one is read: the next one steps back.</summary>
    [MacOsGoldenFact]
    public void AModelWaitsForPixelsThatComeBack()
    {
        RoomPatience.Milliseconds = 50;
        using GltfFiles files = Models(2);
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open, WhenLoaded = static asset => asset.Scene.Visible = false };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        rig.Until(() => page.Models.Count == 1);
        TextureSource first = Map(page.Models[0]);
        files.Hold();
        page.Set(static p => p.Many = ["asset://Demo/t1.gltf"]);
        rig.Until(() => files.IsReading);
        Assert.Null(first.DecodedImage);
        page.Models[0].Scene.Visible = true;
        page.Canvas!.State!.Invalidate();
        rig.Until(() => first.LoadState == TextureLoadState.Reloading);
        files.Go();
        rig.Until(() => page.ManyModels.Count == 1 && page.Canvas.State.Renderer.Info.Memory.Textures == 2 && rig.Canvas.IsIdle);
        Assert.Empty(page.ManyErrors);
        rig.AssertClean();
    }

    /// <summary>Two hidden models of which only one fits: the one that is shown gets its image back, then the other.</summary>
    [MacOsGoldenFact]
    public void DroppedPixelsComeBackAlsoWithoutRoom()
    {
        RoomPatience.Milliseconds = 50;
        using GltfFiles files = Models(2);
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open, WhenLoaded = static asset => asset.Scene.Visible = false };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        WebGPURenderer renderer = page.Canvas!.State!.Renderer;
        rig.Until(() => page.Models.Count == 1);
        TextureSource first = Map(page.Models[0]);
        DecodeScheduler.PendingBytesCap = first.DecodedImage!.ByteCount;
        page.WhenManyLoaded = static asset => asset.Scene.Visible = false;
        page.Set(static p => p.Many = ["asset://Demo/t1.gltf"]);
        rig.Until(() => page.ManyModels.Count == 1);
        GltfAsset second = page.ManyModels[0];
        Assert.Null(first.DecodedImage);
        Assert.NotNull(Map(second).DecodedImage);
        page.Models[0].Scene.Visible = true;
        page.Canvas.State.Invalidate();
        rig.Until(() => renderer.Info.Memory.Textures == 1 && first.LoadState == TextureLoadState.Ready && rig.Canvas.IsIdle);
        second.Scene.Visible = true;
        page.Canvas.State.Invalidate();
        rig.Until(() => renderer.Info.Memory.Textures == 2 && rig.Canvas.IsIdle);
        Assert.Equal(0, renderer.Info.Render.Errors);
        rig.AssertClean();
    }

    /// <summary>A dispatcher that runs a post on another thread must not touch an image that waits for room.</summary>
    [MacOsGoldenFact]
    public void AWaitingImageIgnoresAPostOnAnotherThread()
    {
        RoomPatience.Milliseconds = 50;
        using GltfFiles files = Models(2);
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open, WhenLoaded = static asset => asset.Scene.Visible = false };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        rig.Until(() => page.Models.Count == 1);
        TextureSource first = Map(page.Models[0]);
        DecodeScheduler.PendingBytesCap = first.DecodedImage!.ByteCount;
        page.WhenManyLoaded = static asset => asset.Scene.Visible = false;
        page.Set(static p => p.Many = ["asset://Demo/t1.gltf"]);
        rig.Until(() => page.ManyModels.Count == 1);
        RoomPatience.Milliseconds = 60_000;
        page.Models[0].Scene.Visible = true;
        page.Canvas!.State!.Invalidate();
        rig.Until(() => first.LoadState == TextureLoadState.Failed);
        rig.Settle();
        rig.PostElsewhere(true);
        int before = rig.PostsElsewhere;
        page.Set(static p => p.Many = []); // Its pixels leave, which wakes the image.
        _ = rig.Canvas.Frame();
        Assert.True(SpinWait.SpinUntil(() => rig.PostsElsewhere > before, 5000));
        Assert.Equal(TextureLoadState.Failed, first.LoadState);
        rig.PostElsewhere(false);
        GltfImageOrigin.WakeCrowded();
        rig.Until(() => page.Canvas.State.Renderer.Info.Memory.Textures == 1 && rig.Canvas.IsIdle);
        rig.AssertClean();
    }

    /// <summary>The post that would drop undrawn pixels is refused: the waiting model does not hang.</summary>
    [Fact]
    public void AfterARefusedDropReloadTriesAgain()
    {
        RoomPatience.Milliseconds = 600;
        using var loop = new DocumentTests.Loop();
        using GltfFiles files = Models(2);
        GltfSlot? again = null;
        var loader = new GLTFLoader(files.Open, loop.Manager);
        using var undrawn = new GltfSlot(static () => { });
        using var slot = again = new GltfSlot(() => GltfHooks.UseGltf(again!, loader, "asset://Demo/t1.gltf"));
        _ = GltfHooks.UseGltf(undrawn, loader, "asset://Demo/t0.gltf");
        loop.Wait(() => undrawn.Asset is not null);
        int starts = 0;
        loader.Manager.Progress += progress => starts += progress.Stage == LoadStage.Started ? 1 : 0;
        _ = GltfHooks.UseGltf(slot, loader, "asset://Demo/t1.gltf");
        loop.Wait(() => starts == 1 && GltfLoadQueue.Count == 1 && AssetWorker.Requests.CurrentCount == 5);
        long settled = Environment.TickCount64 + 100;
        loop.Wait(() => Environment.TickCount64 > settled); // Its last start found no room: only the timer runs now.
        Assert.True(slot.IsLoading);
        loop.RejectPosts = true;
        Assert.True(SpinWait.SpinUntil(() => !slot.IsLoading, 5000));
        loop.RejectPosts = false;
        slot.Reload();
        loop.Wait(() => slot.Asset is not null);
        Assert.Null(Map(undrawn.Asset!).DecodedImage);
    }

    /// <summary>A timer that was stopped after it fired neither drops pixels nor ends the timer that follows it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStoppedPatienceDoesNotDisturbTheNext(bool refused)
    {
        using var posted = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        var posts = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        bool first = true;
        using var manager = new LoadingManager(CancellationToken.None, action =>
        {
            bool wasFirst = first;
            first = false;
            if (wasFirst && refused)
            {
                posted.Release();
                go.Wait();
                return false;
            }

            posts.Enqueue(action);
            posted.Release();
            return true;
        }, static _ => true);
        int retries = 0;
        int lost = 0;
        var patience = new RoomPatience(() => manager, () => retries++, _ => lost++);
        RoomPatience.Milliseconds = 1;
        patience.Start(0);
        Assert.True(posted.Wait(5000));
        patience.Stop();
        RoomPatience.Milliseconds = 200;
        patience.Start(0);
        go.Release();
        if (!refused)
        {
            Assert.True(posts.TryDequeue(out Action? stale));
            stale();
            Assert.Equal(0, retries);
        }

        Assert.True(posted.Wait(5000));
        Assert.True(posts.TryDequeue(out Action? drop));
        drop();
        Assert.Equal((1, 0), (retries, lost));
    }

    [Fact]
    public void ADropOnAnotherThreadDoesNothing()
    {
        using var ended = new ManualResetEventSlim();
        using var manager = new LoadingManager(CancellationToken.None, static action =>
        {
            _ = Task.Run(action);
            return true;
        }, static _ => true);
        int retries = 0;
        LoadingManager? lost = null;
        RoomPatience.Milliseconds = 1;
        new RoomPatience(() => manager, () => retries++, owner =>
        {
            lost = owner;
            ended.Set();
        }).Start(0);
        Assert.True(ended.Wait(5000));
        Assert.Same(manager, lost);
        Assert.Equal(0, retries);
    }

    /// <summary>Two visible models of which only one image fits return after a purge, one after the other.</summary>
    [MacOsGoldenFact]
    public void VisibleModelsDoNotDropEachOther()
    {
        using GltfFiles files = Models(2);
        var page = new GltfPage { Open = files.Open, Many = ["asset://Demo/t0.gltf", "asset://Demo/t1.gltf"] };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        WebGPURenderer renderer = page.Canvas!.State!.Renderer;
        int decodes = 0;
        page.WhenManyLoaded = asset => DecodeScheduler.PendingBytesCap = Map(asset).DecodedImage!.ByteCount;
        rig.Until(() => renderer.Info.Memory.Textures == 2 && rig.Canvas.IsIdle);
        TextureSource[] sources = [.. page.ManyModels.Select(Map)];
        bool[] had = new bool[2];
        for (int i = 0; i < 5; i++)
        {
            decodes = 0;
            renderer.PurgeTextures();
            rig.Until(() =>
            {
                // Between the posts and the frame, as a slow frame would leave them.
                rig.PostsOnly();
                for (int k = 0; k < 2; k++)
                {
                    bool has = sources[k].DecodedImage is not null;
                    if (has && !had[k]) decodes++;
                    had[k] = has;
                }

                return renderer.Info.Memory.Textures == 2 && rig.Canvas.IsIdle;
            });
            Assert.InRange(decodes, 0, 2); // Pixels that are drawn in the step that publishes them are not seen.
        }

        Assert.Equal(0, renderer.Info.Render.Errors);
        rig.AssertClean();
    }

    /// <summary>A hot reload between the load and the drawing: pixels can still be dropped, and come back.</summary>
    [MacOsGoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void UndrawnPixelsSurviveAHotReload(bool droppedBefore)
    {
        RoomPatience.Milliseconds = 50;
        using GltfFiles files = Models(2);
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open, WhenLoaded = static asset => asset.Scene.Visible = false };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        rig.Until(() => page.Models.Count == 1);
        TextureSource first = Map(page.Models[0]);
        if (!droppedBefore) RaviaHotReloadRegistry.NotifyHotReload([typeof(string)]);
        page.Set(static p => p.Many = ["asset://Demo/t1.gltf"]);
        rig.Until(() => page.ManyModels.Count == 1 && rig.Canvas.IsIdle);
        Assert.Null(first.DecodedImage);
        if (droppedBefore) RaviaHotReloadRegistry.NotifyHotReload([typeof(string)]);
        page.Models[0].Scene.Visible = true;
        page.Canvas!.State!.Invalidate();
        rig.Until(() => page.Canvas.State.Renderer.Info.Memory.Textures == 2 && rig.Canvas.IsIdle);
        rig.AssertClean();
    }

    /// <summary>A model without images needs only the memory for its file, whatever else is fetched.</summary>
    [MacOsGoldenFact]
    public void AModelWithoutImagesDoesNotWaitForAFetch()
    {
        using GltfFiles files = Models(1);
        using var gate = new GatedFetcher(Path.Combine(GoldenScenes.Directory, "textures", "uv_grid.png"));
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open, WhenLoaded = static asset => asset.Scene.Visible = false };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        rig.Until(() => page.Models.Count == 1);
        page.Set(static p => p.Many = [GltfFiles.Scene]);
        rig.Until(() => GltfLoadQueue.Count == 1);
        Texture texture = new TextureLoader(gate).Load(ImageSource.FromUri("https://example.invalid/grid.png"));
        page.Models[0].Scene.Visible = true;
        page.Canvas!.State!.Invalidate();
        rig.Until(() => page.ManyModels.Count == 1);
        Assert.False(texture.Source.HasPixels);
        gate.Open();
        rig.Until(() => texture.Source.HasPixels);
        texture.Dispose();
        rig.AssertClean();
    }

    /// <summary>A texture that was loaded ahead does not take the memory for files, so it stays.</summary>
    [MacOsGoldenFact]
    public void MakingRoomKeepsTexturesThatAreNotInTheWay()
    {
        using GltfFiles files = Models(1);
        using var gate = new GatedFetcher(Path.Combine(GoldenScenes.Directory, "textures", "uv_grid.png"));
        gate.Open();
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open, WhenLoaded = static asset => asset.Scene.Visible = false };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        rig.Until(() => page.Models.Count == 1);
        Texture texture = new TextureLoader(gate).Load(ImageSource.FromUri("https://example.invalid/grid.png"));
        rig.Until(() =>
        {
            DecodeScheduler.DrainCompletions();
            return texture.Source.HasPixels;
        });
        DecodeScheduler.PendingBytesCap = 1;
        DecodeScheduler.MakeRoom(0);
        Assert.Null(Map(page.Models[0]).DecodedImage);
        Assert.True(texture.Source.HasPixels);
        Assert.True(DecodeScheduler.HasRoom(0));
        Assert.False(DecodeScheduler.HasRoom(1));
        DecodeScheduler.MakeRoom(1);
        Assert.True(DecodeScheduler.HasRoom(1));
        Assert.False(texture.Source.HasPixels);
        texture.Dispose();
        rig.AssertClean();
    }

    /// <summary>Memory that the system does not take back is lost for the process: the model fails instead of waiting for ever.</summary>
    [MacOsGoldenFact]
    public void LostMemoryIsAnErrorAndNoWait()
    {
        var storage = new LostStorage();
        GltfImageStorage.OverrideForTests.Value = storage;
        AssetWorker.ReserveTransient(1);
        try
        {
            using GltfFiles files = Models(1);
            var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open };
            using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
            rig.Until(() => GltfLoadQueue.Count == 1 && AssetWorker.Requests.CurrentCount == 5 && page.Model!.IsLoading);
            rig.Settle();
            Assert.Empty(page.Errors);
            storage.Lose();
            DecodeScheduler.SignalRoom();
            rig.Until(() => page.Errors.Count == 1);
            Assert.Equal("Limit", page.Errors[0].Code);
            Assert.False(page.Model!.IsLoading);
        }
        finally
        {
            GltfImageStorage.OverrideForTests.Value = null;
            AssetWorker.ReleaseTransient(1);
        }
    }

    /// <summary>Pixels that cannot be dropped, as those of a canvas that does not draw: nothing polls until they are gone.</summary>
    [MacOsGoldenFact]
    public void WaitingForRoomCostsNothing()
    {
        RoomPatience.Milliseconds = 20;
        using GltfFiles files = Models(1);
        var page = new GltfPage { Src = "asset://Demo/t0.gltf", Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page) { SkipIdleFrames = true };
        AssetWorker.ReserveTransient(1);
        bool held = true;
        try
        {
            Func<int> starts = CountStarts(page, files);
            rig.Until(() => starts() == 1 && GltfLoadQueue.Count == 1);
            rig.Settle(100);
            int posts = rig.Posts;
            rig.Settle(400);
            Assert.Equal(posts, rig.Posts);
            Assert.Equal(1, starts());
            Assert.True(page.Model!.IsLoading);
            Assert.True(rig.Canvas.IsIdle);
            held = false;
            AssetWorker.ReleaseTransient(1);
            rig.Until(() => page.Models.Count == 1);
            Assert.Empty(page.Errors);
            rig.AssertClean();
        }
        finally
        {
            if (held) AssetWorker.ReleaseTransient(1);
        }
    }

    /// <summary>A removed model leaves nothing on the GPU of a canvas that lives on.</summary>
    [MacOsGoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARemovedModelFreesTheGpu(bool elementStays)
    {
        using GltfFiles files = Models(1);
        var page = new GltfPage { Show = elementStays, Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page);
        RendererMemoryInfo memory = page.Canvas!.State!.Renderer.Info.Memory;
        rig.Settle();
        var before = Resident();
        page.Set(static p =>
        {
            p.Show = true;
            p.Src = "asset://Demo/t0.gltf";
        });
        rig.Until(() => page.Models.Count == 1 && memory.Textures == before.Textures + 1 && rig.Canvas.IsIdle);
        page.Set(p =>
        {
            p.Show = elementStays;
            p.Src = null;
        });
        rig.Until(() =>
        {
            page.Canvas.State.Invalidate();
            return Resident() == before;
        });
        rig.AssertClean();

        (long Geometries, long Materials, long Textures, long Bytes) Resident() =>
            (memory.Geometries, memory.Materials, memory.Textures, memory.TextureBytes);
    }

    private sealed class LostStorage : GltfImageStorage
    {
        internal void Lose()
        {
            long remaining = 1;
            Assert.False(ReleaseTemporary(1, 1, ref remaining));
            Assert.True(Faulted);
        }

        internal override bool Unmap(nint pointer, long bytes) => false;
    }
}
