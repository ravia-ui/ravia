using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.Addons.Components;
using Ravia.Three.Addons.Loaders;
using ThreeState = Ravia.Three.Components.ThreeState;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Rendering;
using Ravia.Samples.M10.Tests.Samples;
using Ravia.Three.Tests.Loaders;
using Xunit;

namespace Ravia.Samples.M10.Tests.Loaders;

/// <summary>
/// Plan m10c F3a-4 row 8: the gallery page (route 34) looks as in three.js r186, its models fit a phone's loading budget, and
/// the page loads, cancels, fails, recovers, copies and releases them. <c>Goldens/gallery</c> comes from
/// <c>render-goldens.mjs --gallery</c>, which draws the same files in the page's view. Ravia does not draw transmission or the
/// tangents that a file brings: the reference leaves out the first everywhere, and the second for SciFiHelmet
/// (<c>derivedTangents</c>).
/// </summary>
public sealed class GalleryTests
{
    /// <summary>A 512² UASTC image as ASTC, BC7 or ETC2 with all levels: Σ ceil(w/4)·ceil(h/4)·16 B.</summary>
    private const long HalfKChain = 349_552;

    private static string Folder([CallerFilePath] string file = "") =>
        Path.Combine(Path.GetDirectoryName(file)!, "Goldens", "gallery");

    private static JsonDocument Read(string name) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder(), name)));

    /// <summary>A model as the app has it: embedded, or for SciFiHelmet the file beside the app.</summary>
    private static byte[] Model(string file)
    {
        if (file.EndsWith(SciFiHelmet.File, StringComparison.Ordinal)) return File.ReadAllBytes(SciFiHelmet.Locate());
        using Stream? stream = typeof(M10Routes).Assembly.GetManifestResourceStream(file);
        Assert.True(stream is not null, $"{file} is not in the sample");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static JsonElement Expected(JsonDocument reference, string name) => reference.RootElement.GetProperty("models").GetProperty(name);

    /// <summary>
    /// What a model reserves while it loads, and that the GPU then holds exactly its textures. A phone has 32 MiB for loading
    /// and 32 MiB for what stays.
    /// </summary>
    [MacOsGoldenTheory]
    [AstcData("scifi-helmet", 4, 5_592_512, 5)]
    [InlineData("flight-helmet", 15, 15 * HalfKChain, 16)]
    [InlineData("fox", 1, 5_592_404, 1)]
    public void EachModelFitsAPhonesLoadingBudget(string name, int textures, long textureBytes, int grants)
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);
        using JsonDocument views = Read("views.json"), reference = Read("reference.json");
        byte[] file = Model(views.RootElement.GetProperty("models").GetProperty(name).GetProperty("file").GetString()!);
        Assert.Equal(Expected(reference, name).GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(file)));

        using var rig = new ThreeTestRig(64, 64);
        using var loop = new DocumentLoop();

        // As on the page: SciFiHelmet is opened in parts, because a phone refuses a file of its size.
        var store = new Ktx2TestStore();
        store.Files["m.glb"] = file;
        (ModelAssetOpen open, string source) = name == "scifi-helmet" ? ((ModelAssetOpen)SciFiHelmet.Open, SciFiHelmet.Uri) : (store.Open, "asset://Demo/m.glb");
        var camera = new PerspectiveCamera(45, 1, 0.1f, 1000);
        camera.Position.Z = 4;
        var scene = new Scene();

        // The device is ready before the model loads, as in <Gltf>, so Basis images become the device's block format.
        rig.RenderWarm(scene, camera);
        var loader = new GLTFLoader(open, loop.Manager).SetKTX2Loader(new KTX2Loader(open, loop.Manager));
        loader.DetectSupport(rig.Renderer);
        Meter.WaitForEarlierLoads();
        long before = AssetWorker.Retained.Used;
        using var meter = new Meter();
        Task<GltfAsset> task = loader.LoadAsync(source);
        loop.Wait(() => task.IsCompleted);
        using (GltfAsset asset = task.GetAwaiter().GetResult())
        {
            long kept = AssetWorker.Retained.Used - before;
            Console.WriteLine($"gallery {name}: loading {meter.Loading:N0} B, highest kept {meter.Kept - before:N0} B, kept {kept:N0} B");
            Assert.Equal(grants, meter.Grants);
            Assert.InRange(meter.Loading, Meter.PhoneBuffers + 1, 32L << 20);
            Assert.InRange(kept, 1, 32L << 20);
            Assert.InRange(meter.Kept - before, kept, 32L << 20);

            // Far away and small, so that every mesh is drawn.
            asset.Scene.Scale.Set(0.001f, 0.001f, 0.001f);
            scene.Add(asset.Scene);
            for (int i = 0; i < 600 && (rig.Renderer.Info.Memory.Textures != textures || rig.Renderer.Info.Memory.TextureWorkBytes != 0); i++)
            {
                loop.Wait(() => !loop.HasPendingPost);
                rig.Frame();
                Thread.Sleep(1);
            }

            rig.Frame();
            RendererInfo info = rig.Renderer.Info;
            Assert.Equal((0L, (long)textures, textureBytes), (info.Render.Errors, info.Memory.Textures, info.Memory.TextureBytes));
            Assert.False(info.Memory.TexturesOverBudget);
        }

        Assert.Equal(before, AssetWorker.Retained.Used);
    }

    /// <summary>
    /// The page's own scene, camera, lights, tone mapping and background, drawn at the size of the reference. Nothing here
    /// repeats the page's numbers, so a change of the page shows as a difference.
    /// </summary>
    [MacOsGoldenTheory]
    [AstcData("scifi-helmet", "SciFiHelmet")]
    [InlineData("flight-helmet", "FlightHelmet")]
    [InlineData("fox", "Fox")]
    public void ThePageLooksAsInThreeJs(string name, string model)
    {
        Assert.True(GoldenRender.CanRun(out string reason), reason);
        using JsonDocument views = Read("views.json"), reference = Read("reference.json");
        int size = views.RootElement.GetProperty("size").GetInt32();
        var page = new LoaderGallery();
        using GltfRig<LoaderGallery> route = Open(page);
        Pick(page, model);
        Settle(route);
        ThreeState state = page.Canvas!.State!;
        long textures = state.Renderer.Info.Memory.Textures;
        var own = Assert.IsType<PerspectiveCamera>(state.Camera);
        PerspectiveCamera camera = own.Clone();
        camera.Aspect = 1;
        camera.UpdateProjectionMatrix();

        using var rig = new ThreeTestRig(size, size, parameters: new WebGPURendererParameters { Antialias = state.Renderer.Antialias, Alpha = state.Renderer.Alpha });
        var clear = new Color();
        rig.Renderer.SetClearColor(state.Renderer.GetClearColor(ref clear), state.Renderer.GetClearAlpha());
        rig.Renderer.ToneMapping = state.Renderer.ToneMapping;
        rig.Renderer.ToneMappingExposure = state.Renderer.ToneMappingExposure;
        rig.RenderWarm(state.Scene, camera);
        for (int i = 0; i < 2000 && (rig.Renderer.Info.Memory.Textures != textures || rig.Renderer.Info.Memory.TextureWorkBytes != 0); i++)
        {
            route.RunPosts();
            rig.Frame();
            Thread.Sleep(1);
        }

        rig.Frame();
        RendererInfo info = rig.Renderer.Info;
        Assert.Equal((0L, textures), (info.Render.Errors, info.Memory.Textures));
        Assert.Equal(Expected(reference, name).GetProperty("triangles").GetInt64(), info.Render.Triangles);
        GoldenThreshold limit = GoldenThreshold.Default;
        RgbaImage golden = RgbaImage.LoadPng(Path.Combine(Folder(), name + ".png"));

        // The comparison puts both on black, so it cannot tell a transparent background from a black one.
        Assert.Equal((true, 0f), (state.Renderer.Alpha, state.Renderer.GetClearAlpha()));
        Assert.Equal((0, 0), (golden.Pixels[3], rig.Harness.Pixels[3]));
        DiffResult diff = PerceptualDiff.Compare(golden, rig.Harness.Pixels, GoldenRender.Background, limit.DeltaE);
        Console.WriteLine($"gallery {name}: {diff}");
        Assert.True(diff.FailingRatio <= limit.FailingRatio, diff.ToString());
    }

    /// <summary>The note beside each committed model names the file that is there, and a phone accepts its size.</summary>
    [Theory]
    [InlineData("flight-helmet")]
    [InlineData("fox")]
    public void TheNoteNamesTheCommittedFile(string name)
    {
        byte[] file = Model($"Models/{name}.glb");
        Assert.InRange(file.Length, 1, (8 << 20) - 1);
        string note = File.ReadAllText(Path.GetFullPath(Path.Combine(Folder(), "../../../../../samples/Ravia.Samples.M10.Shared/Models", name + ".md")));
        Assert.Contains($"{file.Length.ToString("N0", CultureInfo.InvariantCulture)} B, SHA-256 `{Convert.ToHexStringLower(SHA256.HashData(file))}`", note, StringComparison.Ordinal);
    }

    /// <summary>The page with its real models, one step after another as a person would tap.</summary>
    [MacOsGoldenFact]
    public async Task ThePageLoadsFailsRecoversCopiesAndReleases()
    {
        long before = F3Admission.Assets.Used;
        using (var page = await Page.OpenAsync())
        {
            await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
            page.IsIdle();
            Assert.Equal(94_722, page.Info.Render.Triangles);

            await page.Tap("gallery-broken");
            await page.Shows("FlightHelmet · failed: MissingAsset");
            page.IsIdle();
            await page.Tap("gallery-load");
            await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");

            await page.Tap("gallery-purge");
            Assert.InRange(page.Info.Memory.Textures, 0, 14);
            await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");

            await page.Pick(2);
            await page.Shows("Fox · 576 triangles · textures 5.3 MiB");
            Assert.Contains("tomkranis", await page.Text("gallery-credit"), StringComparison.Ordinal);
            Assert.Contains("Survey, Walk, Run", await page.Text("gallery-note"), StringComparison.Ordinal);

            // The copy shares geometry and texture with the model.
            await page.Tap("gallery-clone");
            await page.Shows("Fox · 2 × 576 triangles · textures 5.3 MiB");
            page.IsIdle();
            Assert.Equal(2 * 576, page.Info.Render.Triangles);
            await page.Tap("gallery-clone");
            await page.Shows("Fox · 576 triangles · textures 5.3 MiB");
            page.IsIdle();
            Assert.Equal(576, page.Info.Render.Triangles);
            await page.Tap("gallery-clone");
            await page.Shows("Fox · 2 × 576 triangles · textures 5.3 MiB");

            await page.Tap("gallery-unmount");
            await page.Shows("Fox · removed · textures 0.0 MiB");
            page.IsIdle();
            NothingIsLeft(before);
            Assert.Equal((0L, 0L, 0L, 0L, 0L), page.OnTheGpu);

            // Without a model these do nothing.
            foreach (string key in new[] { "gallery-clone", "gallery-cancel", "gallery-unmount" }) await page.Tap(key);
            await page.Shows("Fox · removed · textures 0.0 MiB");

            await page.Tap("gallery-load");
            await page.Tap("gallery-cancel");
            await page.Shows("Fox · cancelled");
            page.IsIdle();
            NothingIsLeft(before);
            Assert.Equal((1L, 1L, 0L, 0L, 0L), page.OnTheGpu); // The placeholder.
            await page.Tap("gallery-load");
            await page.Shows("Fox · 576 triangles · textures 5.3 MiB");

            // A copy leaves with its model.
            await page.Tap("gallery-clone");
            await page.Pick(1);
            await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        }

        NothingIsLeft(before);
    }

    /// <summary>The page goes away while a model and its copy are on screen.</summary>
    [MacOsGoldenFact]
    public async Task ClosingThePageReleasesTheCopy()
    {
        long before = F3Admission.Assets.Used;
        using (var page = await Page.OpenAsync())
        {
            await page.Pick(2);
            await page.Shows("Fox · 576 triangles · textures 5.3 MiB");
            await page.Tap("gallery-clone");
            await page.Shows("Fox · 2 × 576 triangles · textures 5.3 MiB");
            Assert.NotEqual(before, F3Admission.Assets.Used);
        }

        NothingIsLeft(before);
    }

    [MacOsGoldenTheory]
    [AstcData("SciFiHelmet · 23,358 triangles · textures 5.3 MiB")]
    public async Task TheAstcModelLoads(string expected)
    {
        using var page = await Page.OpenAsync();
        await page.Pick(0);
        await page.Shows(expected);
        page.IsIdle();
        Assert.Equal(23_358, page.Info.Render.Triangles);
    }

    /// <summary>
    /// Most desktop GPUs have no ASTC. The page starts with a model that works there, says why SciFiHelmet does not, and goes on.
    /// </summary>
    [MacOsGoldenFact]
    public async Task WithoutAstcOnlySciFiHelmetFails()
    {
        using var page = await Page.OpenAsync();
        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        page.OnlyPlainTextures();
        await page.Pick(0);
        await page.Shows("SciFiHelmet · failed: UnsupportedFormat");
        Assert.Contains("UnsupportedFormat", await page.Text("gallery-note"), StringComparison.Ordinal);
        page.IsIdle();
        await page.Pick(1);
        await page.Shows("FlightHelmet · 94,722 triangles · textures 20.0 MiB"); // As RGBA8, four times the size.
        await page.Pick(2);
        await page.Shows("Fox · 576 triangles · textures 5.3 MiB");
        page.IsIdle();
    }

    /// <summary>Textures that do not fit: the line says so, the canvas rests, and room brings the rest without a tap.</summary>
    [MacOsGoldenFact]
    public async Task TexturesOverTheLimitAreReportedAndArriveLater()
    {
        long limit = WebGPURenderer.MaxTextureBytes;
        using var page = await Page.OpenAsync();
        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        CompressedChain[] chains = page.Chains();
        Assert.Equal(15, chains.Length);
        try
        {
            WebGPURenderer.MaxTextureBytes = TextureBudget.UsedBytes - page.Info.Memory.TextureBytes + (3 * HalfKChain);
            await page.Tap("gallery-purge");
            await page.Shows("FlightHelmet · 94,722 triangles · textures 3 of 15 · over the texture limit");

            // Those that do not fit are read too, and each arrival draws a frame. Their bytes then wait in memory.
            page.Until(() => page.Info.Memory.Textures == 3 && chains.Count(static c => c.Data is not null) == 12 && !chains.Any(static c => c.Reopening));
            page.IsIdle();
            Assert.Equal("FlightHelmet · 94,722 triangles · textures 3 of 15 · over the texture limit", await page.Status());
        }
        finally
        {
            WebGPURenderer.MaxTextureBytes = limit;
        }

        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        page.IsIdle();
    }

    /// <summary>After a purge the textures are read again. While that is held up, the canvas does not draw frame after frame.</summary>
    [MacOsGoldenFact]
    public async Task TheCanvasRestsWhileTexturesAreHeldUp()
    {
        using var page = await Page.OpenAsync();
        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        page.IsIdle();
        Assert.True(AssetWorker.Worker.Wait(5000));
        try
        {
            await page.Tap("gallery-purge");
            await page.Shows("FlightHelmet · 94,722 triangles · textures 0 of 15");
            page.IsIdle();
        }
        finally
        {
            _ = AssetWorker.Worker.Release();
        }

        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        page.IsIdle();
    }

    public enum Change { Cancel, Unmount, Pick }

    /// <summary>
    /// A finished model or an error can reach the page between a tap and the render that follows it. The page must keep what
    /// the tap said. The result is held back here until the tap has happened.
    /// </summary>
    [MacOsGoldenTheory]
    [InlineData(Change.Cancel, false)]
    [InlineData(Change.Cancel, true)]
    [InlineData(Change.Unmount, false)]
    [InlineData(Change.Unmount, true)]
    [InlineData(Change.Pick, false)]
    [InlineData(Change.Pick, true)]
    public void AResultThatArrivesAfterTheTapIsIgnored(Change change, bool broken)
    {
        var page = new LoaderGallery();
        using GltfRig<LoaderGallery> rig = Open(page);
        if (broken) Break(page);
        else Load(page);
        _ = rig.Canvas.Frame();
        HoldResult(rig);
        Gltf tag = Tag(page)!;
        Assert.Null((object?)tag.Asset ?? tag.Error);
        Assert.Equal("loading…", State(page));

        switch (change)
        {
            case Change.Cancel: Cancel(page); break;
            case Change.Unmount: Remove(page); break;
            default: Pick(page, "Fox"); break;
        }

        string? said = State(page);
        long triangles = Triangles(page);
        rig.RunPosts();
        Assert.True(broken ? tag.Error is { Code: "MissingAsset" } : tag.Asset is not null, "The result did not arrive after the tap.");
        Assert.Equal((said, triangles), (State(page), Triangles(page)));

        long frames = page.Canvas!.State!.FrameCount;
        if (change == Change.Pick)
        {
            Settle(rig);
            Assert.Equal(576, Triangles(page));
        }
        else
        {
            rig.Settle(200);
            Assert.Equal((said, triangles), (State(page), Triangles(page)));
            Assert.InRange(page.Canvas.State.FrameCount - frames, 0, 60);
            Assert.True(rig.Canvas.IsIdle);
            Assert.Equal(0, rig.Leaked);
            Load(page);
            Settle(rig);
            Assert.Equal(94_722, Triangles(page));
        }

        rig.AssertClean();
    }

    /// <summary>A shown model costs nothing per frame, and nothing when the page renders again or the same entry is picked.</summary>
    [MacOsGoldenFact]
    public void TheSettledPageAllocatesNothing()
    {
        var page = new LoaderGallery();
        using GltfRig<LoaderGallery> rig = Open(page);
        ThreeState state = page.Canvas!.State!;
        for (int i = 0; i < 60; i++) Step();
        long frames = state.FrameCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Step();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(frames + 200, state.FrameCount);

        void Step()
        {
            Pick(page, "FlightHelmet");
            StateHasChanged(page);
            state.Invalidate();
            _ = rig.Canvas.Frame();
        }
    }

    /// <summary>Two taps can come before one render, for example after a slow frame. The last one counts.</summary>
    [MacOsGoldenFact]
    public async Task TheLastOfTwoTapsInOneFrameCounts()
    {
        using var page = await Page.OpenAsync();
        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        await page.Tap("gallery-unmount");
        await page.Shows("FlightHelmet · removed · textures 0.0 MiB");
        page.InOneFrame(Load, Cancel);
        await page.Shows("FlightHelmet · cancelled");
        page.IsIdle();
        Assert.Equal("FlightHelmet · cancelled", await page.Status());

        page.InOneFrame(Load);
        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        page.InOneFrame(Remove, Load);
        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");

        // The model on screen is about to go, so there is nothing to copy.
        page.InOneFrame(Load, ToggleClone);
        await page.Shows("FlightHelmet · 94,722 triangles · textures 5.0 MiB");
        page.IsIdle();
        Assert.Equal(94_722, page.Info.Render.Triangles);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void Load(LoaderGallery page);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void Break(LoaderGallery page);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void Pick(LoaderGallery page, string? name);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void StateHasChanged(RaviaComponent page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_gltf")]
    private static extern ref Gltf? Tag(LoaderGallery page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_state")]
    private static extern ref string? State(LoaderGallery page);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_triangles")]
    private static extern ref long Triangles(LoaderGallery page);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void Cancel(LoaderGallery page);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void Remove(LoaderGallery page);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ToggleClone(LoaderGallery page);

    /// <summary>The page in a rig that holds back posts, with its first model on screen.</summary>
    private static GltfRig<LoaderGallery> Open(LoaderGallery page)
    {
        var rig = new GltfRig<LoaderGallery>(page, width: 480, height: 800);
        try
        {
            Settle(rig);
            return rig;
        }
        catch
        {
            rig.Dispose();
            throw;
        }
    }

    /// <summary>Until the model is on screen with all its textures and the host sleeps.</summary>
    private static void Settle(GltfRig<LoaderGallery> rig)
    {
        rig.Until(() => State(rig.Page) is null && Tag(rig.Page)?.Asset is not null && !rig.HasPosts && rig.Canvas.IsIdle &&
            AssetWorker.Worker.CurrentCount == 1 && rig.Page.Canvas!.State!.Renderer.Info.Memory is { Textures: > 0, TextureWorkBytes: 0 });
        rig.Settle();
    }

    /// <summary>
    /// Steps until the load has ended and the last post, which hands over the result, waits. A load first queues itself on the
    /// canvas; the frame after that lets it post the result.
    /// </summary>
    private static void HoldResult(GltfRig<LoaderGallery> rig)
    {
        ThreeState state = rig.Page.Canvas!.State!;
        for (long until = Environment.TickCount64 + 10_000; ; Thread.Sleep(1))
        {
            Assert.True(Environment.TickCount64 < until, "The load did not end.");
            rig.RunPosts();
            bool ended = state.AssetPump is { Count: > 0 };
            _ = rig.Canvas.Frame();
            if (ended) break;
        }

        Assert.True(SpinWait.SpinUntil(() => rig.HasPosts, 10_000));
    }

    /// <summary>The worker returns its memory on its own thread.</summary>
    private static void NothingIsLeft(long before) =>
        Assert.True(SpinWait.SpinUntil(() => F3Admission.Assets.Used == before, 5000), $"{F3Admission.Assets.Used - before} B are left");

    /// <summary>
    /// The highest reservations of one load, taken at every reservation and release. Each job of the parser first takes the
    /// whole share of the platform and then returns what it did not need, and the decoding of a PNG takes the whole share too.
    /// Those grants say nothing about a phone, so only the values below the share count.
    /// </summary>
    private sealed class Meter : IDisposable
    {
        /// <summary>The parser's two buffers, half of the platform's share: 64 MiB here, 16 MiB on a phone.</summary>
        internal const long PhoneBuffers = 16L << 20;

        private readonly Lock _sync = new();
        private readonly long _buffers = AssetWorker.Transient.Limit / 2;
        private long _last = AssetWorker.Transient.Used;
        private long _loading;
        private long _kept = AssetWorker.Retained.Used;
        private int _grants;

        /// <summary>An earlier test can leave a decode behind that still returns its memory.</summary>
        internal static void WaitForEarlierLoads() => Assert.True(SpinWait.SpinUntil(static () => AssetWorker.Transient.Used == 0 &&
            AssetWorker.Worker.CurrentCount == 1 && AssetWorker.Requests.CurrentCount == 5, 5000), "An earlier load did not end.");

        internal Meter()
        {
            Assert.Equal(0, _last);
            AssetWorker.Transient.Observer = used =>
            {
                lock (_sync)
                {
                    // From the whole share to less, but not to nothing: a job returns what it does not need.
                    if (_last == AssetWorker.Transient.Limit && used > _buffers && used < _last) _grants++;
                    if (used < AssetWorker.Transient.Limit) _loading = System.Math.Max(_loading, used);
                    _last = used;
                }
            };
            AssetWorker.Retained.Observer = used =>
            {
                lock (_sync) _kept = System.Math.Max(_kept, used);
            };
        }

        /// <summary>The highest use while loading, with the buffers of a phone.</summary>
        internal long Loading { get { lock (_sync) return _loading - _buffers + PhoneBuffers; } }

        /// <summary>The highest use of what stays.</summary>
        internal long Kept { get { lock (_sync) return _kept; } }

        /// <summary>How many jobs returned the unused part of their share: one for the file and one for each KTX2 image.</summary>
        internal int Grants { get { lock (_sync) return _grants; } }

        public void Dispose() => AssetWorker.Transient.Observer = AssetWorker.Retained.Observer = null;
    }

    private sealed class Page(LoaderGallery page, RaviaTestHost host) : IDisposable
    {
        internal static async Task<Page> OpenAsync()
        {
            var page = new LoaderGallery();
            var host = RaviaTestHost.Create(page, new RaviaTestHostOptions { LogicalWidth = 480, LogicalHeight = 800, EnableGpuRendering = true });
            try
            {
                Assert.NotNull(await host.FindByKeyAsync("gallery-status"));
                return new Page(page, host);
            }
            catch
            {
                host.Dispose();
                throw;
            }
        }

        internal RendererInfo Info => page.Canvas!.State!.Renderer.Info;

        /// <summary>The distinct compressed images of what is on screen.</summary>
        internal CompressedChain[] Chains()
        {
            var chains = new HashSet<CompressedChain>(ReferenceEqualityComparer.Instance);
            page.Canvas!.State!.Scene.Traverse(node =>
            {
                if (node is not Mesh { Material: MeshStandardMaterial material }) return;
                foreach (Texture? map in new[] { material.Map, material.NormalMap, material.RoughnessMap, material.MetalnessMap, material.AoMap, material.EmissiveMap })
                {
                    if (map?.Source.Compressed is { } chain) _ = chains.Add(chain);
                }
            });
            return [.. chains];
        }

        internal void Until(Func<bool> done)
        {
            for (long until = Environment.TickCount64 + 10_000; !done(); Step()) Assert.True(Environment.TickCount64 < until, "Timed out.");
        }

        internal long Frames => page.Canvas!.State!.FrameCount;

        /// <summary>What the page's renderer holds: geometries, materials, textures, their bytes and staged bytes.</summary>
        internal (long, long, long, long, long) OnTheGpu =>
            (Info.Memory.Geometries, Info.Memory.Materials, Info.Memory.Textures, Info.Memory.TextureBytes, Info.Memory.TextureWorkBytes);

        /// <summary>From now on the renderer says that it has no block-compressed textures.</summary>
        internal void OnlyPlainTextures()
        {
            WebGPURenderer renderer = page.Canvas!.State!.Renderer;
            Assert.True(renderer.DeviceReady);
            renderer.AssetMask = WebGPURenderer.AssetCapsRgba8; // Read from the device again only when that changes.
        }

        /// <summary>What the buttons do, without the render that a tap of the test host brings.</summary>
        internal void InOneFrame(params ReadOnlySpan<Action<LoaderGallery>> taps)
        {
            foreach (Action<LoaderGallery> tap in taps) tap(page);
        }

        internal async Task<string> Text(string key) => (await host.FindByKeyAsync(key))?.Text ?? "";

        internal Task<string> Status() => Text("gallery-status");

        internal Task Tap(string key) => host.TapAsync(UiTarget.ByKey(key));

        internal Task Pick(int model) => host.PickAsync("gallery-model", model);

        internal async Task Shows(string expected)
        {
            string actual = "";
            for (long until = Environment.TickCount64 + 10_000; Environment.TickCount64 < until; Thread.Sleep(2))
            {
                _ = host.AdvanceTime(1f / 60);
                actual = await Status();
                if (actual == expected) return;
            }

            Assert.Fail($"The page shows \"{actual}\" and not \"{expected}\"");
        }

        /// <summary>After a moment the canvas and the host draw nothing any more, not even the last scene again.</summary>
        internal void IsIdle()
        {
            for (int i = 0; i < 60; i++) Step();
            (long, long, long) drawn = (Frames, Info.Calls, Info.Frame);
            for (int i = 0; i < 30; i++) Step();
            Assert.Equal(drawn, (Frames, Info.Calls, Info.Frame));
            host.AssertIdleZeroRenders();
        }

        internal void Step(int wait = 1)
        {
            _ = host.AdvanceTime(1f / 60);
            Thread.Sleep(wait);
        }

        public void Dispose() => host.Dispose();
    }
}
