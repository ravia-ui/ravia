using Ravia.Three.Addons.Components;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>Plan m10c F3a-4, rows 1 and 3: what a page sees of <c>&lt;Gltf&gt;</c>.</summary>
public sealed class GltfComponentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheModelReplacesItsPlaceholderInOneStep(bool inline)
    {
        using var files = new GltfFiles();
        files.Hold();
        var page = new GltfPage { Src = GltfFiles.Scene, Open = files.Open, Cast = true };
        using var rig = new GltfRig<GltfPage>(page, inline);
        rig.Until(() => files.IsReading);
        rig.Settle();
        Gltf model = page.Model!;
        Assert.True(model.IsLoading);
        Assert.Null(model.Asset);
        Assert.Equal(["child", "placeholder"], Names(model));
        Assert.True(rig.Canvas.IsIdle);

        bool casts = false;
        page.WhenLoaded = asset => casts = Meshes(asset).All(m => m.CastShadow && !m.ReceiveShadow);
        files.Go();
        rig.Until(() => model.Asset is not null && rig.Canvas.IsIdle);
        Assert.Same(Assert.Single(page.Models), model.Asset);
        Assert.Same(model.Object, model.Asset!.Scene.Parent);
        Assert.Equal(["child", ""], Names(model));
        Assert.True(casts);
        Assert.False(model.IsLoading);
        Assert.Equal(0, page.BadFrames);
        Assert.Equal(0, page.Canvas!.State!.Renderer.Info.Render.Errors);

        long frames = page.Canvas.State.FrameCount;
        page.Set(p => p.Receive = true);
        rig.Settle();
        Assert.All(Meshes(model.Asset), m => Assert.True(m.CastShadow && m.ReceiveShadow));
        Assert.Equal(frames + 1, page.Canvas.State.FrameCount);
        page.Set(static _ => { });
        rig.Settle();
        Assert.Equal((1, 1), (files.Opens, page.Models.Count));
        Assert.Equal(frames + 1, page.Canvas.State.FrameCount);
        rig.AssertClean();
    }

    [Theory]
    [InlineData(GltfFiles.Missing, "MissingAsset", "")]
    [InlineData(GltfFiles.Broken, "Malformed", "/scenes/0")]
    [InlineData("nowhere", "InvalidSource", "")]
    [InlineData("https://example.com/a.glb", "HttpDisabled", "")]
    public void AnErrorKeepsThePlaceholderAndCanBeRetried(string src, string code, string pointer)
    {
        using var files = new GltfFiles();
        var page = new GltfPage { Src = src, Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page);
        rig.Until(() => page.Errors.Count > 0 && rig.Canvas.IsIdle);
        rig.Settle();
        GltfLoadException error = Assert.Single(page.Errors);
        Assert.Same(error, page.Model!.Error);
        Assert.Equal(code, error.Code);
        Assert.StartsWith(pointer, error.Pointer, StringComparison.Ordinal);
        Assert.False(page.Model.IsLoading);
        Assert.Equal(["child", "placeholder"], Names(page.Model));
        Assert.True(rig.Canvas.IsIdle);

        page.Model.Reload();
        rig.Until(() => page.Errors.Count == 2);
        page.Set(p => p.Src = GltfFiles.Scene);
        rig.Until(() => page.Model.Asset is not null && rig.Canvas.IsIdle);
        Assert.Null(page.Model.Error);
        Assert.Equal((1, 2, 0), (page.Models.Count, page.Errors.Count, page.BadFrames));
        rig.AssertClean();
    }

    [Fact]
    public void NoSourceAndNoLoaderAreNoError()
    {
        using var files = new GltfFiles();
        var page = new GltfPage { Src = "", Open = files.Open, ShowOwn = true };
        using var rig = new GltfRig<GltfPage>(page);
        rig.Settle();
        page.Set(p => { p.Src = GltfFiles.Scene; p.Open = null; });
        rig.Settle();
        Assert.Equal((0, 0, 0), (files.Opens, page.Models.Count, page.Errors.Count));
        Assert.False(page.Model!.IsLoading || page.OwnModel!.IsLoading);
        page.Model.Reload();
        Assert.True(page.Model.Error is null && page.OwnModel!.Error is null);

        // The loader comes later, for example from OnCreated.
        using var manager = new LoadingManager(page.Canvas!.State!, CancellationToken.None);
        page.Set(p => p.Own = new GLTFLoader(files.Open, manager));
        rig.Until(() => page.OwnModel!.Asset is not null);
        rig.AssertClean();
    }

    [Fact]
    public void WithoutADispatcherTheErrorSaysSo()
    {
        using var files = new GltfFiles();
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var page = new GltfPage { Src = GltfFiles.Scene, Open = files.Open };
            using var rig = new Components.CanvasTestRig<GltfPage>(page);
            _ = rig.RunUntilIdle();
            Assert.Equal("NoDispatcher", page.Model!.Error!.Code);
            Assert.Empty(page.Errors);
            Assert.False(page.Model.IsLoading);
            Assert.True(rig.IsIdle);
            GltfLoadException error = page.Model.Error;
            page.Set(static p => p.Src = GltfFiles.Other);
            _ = rig.RunUntilIdle();
            Assert.Same(error, page.Model.Error);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyModelsWaitForAPlaceInsteadOfFailing(bool inline)
    {
        using var files = new GltfFiles();
        files.Hold();
        for (int i = 0; i < 6; i++) files.Files[$"m{i}.glb"] = files.Files["scene.glb"];
        string[] many = [.. Enumerable.Repeat(GltfFiles.Scene, 10), .. Enumerable.Range(0, 6).Select(i => $"asset://Demo/m{i}.glb")];
        var page = new GltfPage { Show = false, Open = files.Open, Many = many };
        using var rig = new GltfRig<GltfPage>(page, inline);
        rig.Until(() => files.IsReading && AssetWorker.Requests.CurrentCount == 0);
        rig.Settle();
        Assert.True(GltfLoadQueue.Count > 0);
        Assert.True(rig.Canvas.IsIdle);
        files.Go();
        rig.Until(() => page.ManyModels.Count == many.Length && rig.Canvas.IsIdle);
        Assert.Empty(page.ManyErrors);
        Assert.Equal(many.Length, page.ManyModels.Distinct().Count());
        Assert.Equal(many.Length, page.ManyModels.Select(a => a.Scene).Distinct().Count());

        page.Set(p => p.Many = many[..^1]);
        rig.Settle();
        Assert.Equal(many.Length - 1, page.ManyModels.Count(a => a.Scene.Parent is not null));
        rig.AssertClean();
    }

    [Fact]
    public void AClosedCanvasDoesNotKeepTheOthersWaiting()
    {
        using var files = new GltfFiles();
        for (int i = 0; i < 5; i++) Assert.True(AssetWorker.Requests.Wait(0));
        int taken = 5;
        try
        {
            var page = new GltfTwoCanvases { LeftSrc = GltfFiles.Scene, RightSrc = GltfFiles.Other, Open = files.Open };
            using var rig = new GltfRig<GltfTwoCanvases>(page);
            rig.Until(() => GltfLoadQueue.Count == 3);
            page.Set(p => p.ShowLeft = false);
            rig.Until(() => GltfLoadQueue.Count == 2);
            AssetWorker.Requests.Release();
            taken--;
            GltfLoadQueue.Signal();
            rig.Until(() => page.Right!.Asset is not null && page.Literal!.Asset is not null);
            for (; taken > 0; taken--) AssetWorker.Requests.Release();
            rig.AssertClean();
        }
        finally
        {
            for (; taken > 0; taken--) AssetWorker.Requests.Release();
        }
    }

    [MacOsGoldenTheory]
    [InlineData(FrameLoop.Demand)]
    [InlineData(FrameLoop.Never)]
    public void ACompressedModelWaitsForTheDeviceOfItsCanvas(FrameLoop loop)
    {
        using var files = new GltfFiles();
        files.Files["ktx2.gltf"] = GltfRoomTests.Textured("albedo.ktx2", ktx2: true);
        files.Files["albedo.ktx2"] = BasisFixture.Uastc(8, 8, 4, 2, 201, 65, 33);
        var page = new GltfPage { Src = "asset://Demo/ktx2.gltf", Open = files.Open, Loop = loop };
        using var rig = new GltfRig<GltfPage>(page);
        // The first frame drew, but the native renderer reports its device only in the next one.
        rig.PostsOnly();
        Assert.False(page.Canvas!.State!.Renderer.DeviceReady);
        Assert.True(page.Model!.IsLoading);
        Assert.Equal(0, files.Opens);
        double time = 0;
        rig.Until(() =>
        {
            if (loop == FrameLoop.Never) page.Canvas.State.Advance(time += 16);
            return page.Models.Count == 1;
        });

        // Loaded once, in a format of the device, and not first as RGBA8.
        var map = Assert.IsType<CompressedTexture>(Assert.IsType<MeshStandardMaterial>(page.Models[0].Materials[0]).Map);
        Assert.NotEqual(CompressedTextureFormat.Rgba8, map.CompressedFormat);
        Assert.False(map.IsUpgrading);
        Assert.Equal(2, files.Opens);
        rig.AssertClean();
    }

    /// <summary>The device goes while a model waits for it, before it was ready for the first time or after.</summary>
    [MacOsGoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AModelThatWaitsForTheDeviceSurvivesADeviceLoss(bool wasReady)
    {
        using var files = new GltfFiles();
        var page = new GltfPage { Src = wasReady ? null : GltfFiles.Scene, Open = files.Open };
        using var rig = new GltfRig<GltfPage>(page);
        global::Ravia.Three.Components.ThreeState state = page.Canvas!.State!;
        if (wasReady)
        {
            rig.Until(() =>
            {
                state.Invalidate();
                return state.Renderer.DeviceReady;
            });
            ((IGpuViewport)state.View!).OnGpuDeviceLost();
            page.Set(static p => p.Src = GltfFiles.Scene);
            _ = rig.Canvas.Frame();
        }

        rig.PostsOnly();
        if (!wasReady)
        {
            Assert.False(state.Renderer.DeviceReady);
            Assert.Equal(0, files.Opens);
            ((IGpuViewport)state.View!).OnGpuDeviceLost();
            rig.PostsOnly();
        }

        rig.Until(() => page.Models.Count == 1);
        Assert.True(state.Renderer.DeviceReady);
        rig.AssertClean();
    }

    /// <summary>Five loads that run take every place. Cancelling them lets the ones behind them start.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancellingEveryRunningLoadLetsTheOthersFinish(bool inline)
    {
        using var files = new GltfFiles();
        files.Hold();
        for (int i = 0; i < 7; i++) files.Files[$"m{i}.glb"] = files.Files["scene.glb"];
        var page = new GltfPage { Show = false, Open = files.Open, Many = [.. Enumerable.Range(0, 5).Select(i => $"asset://Demo/m{i}.glb")] };
        using var rig = new GltfRig<GltfPage>(page, inline);
        rig.Until(() => files.IsReading && AssetWorker.Requests.CurrentCount == 0 && GltfLoadQueue.Count == 0);
        page.Show = true;
        page.ShowOwn = true;
        page.Own = GltfCanvasLoader.For(page.Canvas!.State!, files.Open);
        page.Set(static p => p.Src = "asset://Demo/m5.glb");
        rig.Until(() => GltfLoadQueue.Count == 2);
        rig.Settle();
        page.Set(static p => p.Many = []);
        _ = rig.Canvas.Frame();
        files.Go();
        rig.Until(() => page.Model!.Asset is not null && page.OwnModel!.Asset is not null);
        Assert.Empty(page.ManyModels);
        Assert.Empty(page.Errors);
        rig.AssertClean();
    }

    /// <summary>A model with a label is a button for the keyboard and for screen readers, also while only the placeholder is there.</summary>
    [Fact]
    public void AModelWithALabelIsAButton()
    {
        using var files = new GltfFiles();
        files.Hold();
        var page = new GltfButton { Src = GltfFiles.Scene, Open = files.Open, Label = "Pump" };
        using var rig = new GltfRig<GltfButton>(page);
        rig.Until(() => files.IsReading && rig.Canvas.IsIdle);
        Press();
        files.Go();
        rig.Until(() => page.Model!.Asset is not null && rig.Canvas.IsIdle);
        Press();
        Assert.Equal([false, true], page.Clicks);
        page.Set(static p => p.Label = null);
        rig.Until(() => rig.Canvas.IsIdle);
        Assert.DoesNotContain(rig.Canvas.Controller.BuildAccessibilityTree().Nodes.ToArray(), static n => n.Label == "Pump");
        rig.AssertClean();

        void Press()
        {
            var button = Assert.Single(rig.Canvas.Controller.BuildAccessibilityTree().Nodes.ToArray(), static n => n.Label == "Pump");
            Assert.True(button.Bounds.Width > 0 && button.Bounds.Height > 0);
            Assert.True(rig.Canvas.Controller.PerformAccessibilityPress(button.ComponentId, button.StableKey, button.EventSlotId));
        }
    }

    /// <summary>Names of the group's children in order; a model has none.</summary>
    private static List<string> Names(Gltf model)
    {
        List<string> names = [];
        foreach (Object3D child in model.Object.Children) names.Add(child is GltfScene ? "" : child.Name);
        names.Sort((a, b) => a.Length == 0 ? 1 : b.Length == 0 ? -1 : string.CompareOrdinal(a, b));
        return names;
    }

    private static List<Mesh> Meshes(GltfAsset asset)
    {
        List<Mesh> meshes = [];
        asset.Scene.Traverse(node =>
        {
            if (node is Mesh mesh) meshes.Add(mesh);
        });
        Assert.NotEmpty(meshes);
        return meshes;
    }
}
