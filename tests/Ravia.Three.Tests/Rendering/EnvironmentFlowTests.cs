using Xunit;

namespace Ravia.Three.Tests.Rendering;

public sealed class EnvironmentFlowTests
{
    internal static DataTexture Panorama() => new(Enumerable.Repeat((byte)255, 64 * 32 * 4).ToArray(), 64, 32,
        mapping: ThreeConstants.EquirectangularReflectionMapping);

    [Fact]
    public void PreloadIsDeferredUntilRenderAndExplicitRefreshKeepsTheOldImageOnFailure()
    {
        using var rig = new ThreeTestRig();
        var scene = new Scene();
        var camera = new PerspectiveCamera();
        using var generator = new PMREMGenerator(rig.Renderer);
        var input = Panorama();
        using var target = generator.FromEquirectangular(input);
        target.Prepare();
        target.Prepare();
        Assert.False(target.IsReady);
        Assert.Equal(0, rig.Renderer.SubmitCount);
        rig.RenderWarm(scene, camera);
        Assert.True(target.IsReady);
        Assert.Equal(336, target.Texture.Width);
        Assert.Equal(64, target.Texture.Height);
        Assert.Equal(0, rig.Renderer.Info.Memory.TextureWorkBytes);
        Assert.Equal(64 * 32 * 4 + 336 * 64 * 8, rig.Renderer.Info.Memory.TextureBytes);
        scene.Background = target.Texture;
        rig.Frame();
        Assert.True(rig.Centre[0] > 220);
        long oldBudget = WebGPURenderer.MaxTextureBytes;
        try
        {
            WebGPURenderer.MaxTextureBytes = rig.Renderer.Info.Memory.TextureBytes;
            target.Refresh();
            rig.Frame();
            Assert.False(target.IsReady);
            Assert.True(rig.Renderer.Info.Memory.TexturesOverBudget);
            Assert.True(rig.Centre[0] > 220);
        }
        finally { WebGPURenderer.MaxTextureBytes = oldBudget; }
        rig.Frame();
        Assert.True(target.IsReady);
        rig.Renderer.PurgeTextures();
        Assert.False(target.IsReady);
        rig.Frame();
        Assert.True(target.IsReady);
        input.NeedsPMREMUpdate = true;
        Assert.False(target.IsReady);
        rig.Frame();
        Assert.True(target.IsReady);
        generator.Dispose();
        Assert.Throws<ObjectDisposedException>(() => generator.FromScene(scene));
        target.Dispose();
        input.Dispose();
        Assert.Throws<ObjectDisposedException>(target.Prepare);
    }

    [Fact]
    public void LiveCaptureDoesNotOverwriteAnAlreadySubmittedFrame()
    {
        using var rig = new ThreeTestRig();
        using var generator = new PMREMGenerator(rig.Renderer);
        var room = new Scene { Background = new Color(0xff0000) };
        using var target = generator.FromScene(room, size: 16);
        var scene = new Scene { Background = target.Texture };
        var camera = new PerspectiveCamera();
        rig.RenderWarm(scene, camera);
        Assert.True(target.IsReady);
        Assert.True(rig.Centre[0] > 220);
        long submitted = rig.Renderer.SubmitCount;
        room.Background = new Color(0x0000ff);
        target.Prepare();
        Assert.Equal(submitted, rig.Renderer.SubmitCount);
        rig.Frame();
        Assert.True(rig.Centre[0] > 220);
        target.Refresh();
        rig.Frame();
        Assert.True(rig.Centre[2] > 220);
        room.Background = target.Texture;
        target.Refresh();
        Assert.Throws<InvalidOperationException>(() => rig.Renderer.Render(scene, camera));
        Assert.Equal(0, rig.Renderer.Tracker.WorkBytes);
        room.Background = null;
        rig.Frame();
        Assert.True(target.IsReady);
    }

    [Fact]
    public void InvalidRecipesAndForeignRendererAreRejected()
    {
        using var renderer = new WebGPURenderer();
        using var foreign = new WebGPURenderer();
        using var generator = new PMREMGenerator(renderer);
        var scene = new Scene();
        Assert.Throws<ArgumentOutOfRangeException>(() => generator.FromScene(scene, sigma: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => generator.FromScene(scene, near: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => generator.FromScene(scene, far: .1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => generator.FromScene(scene, size: 8));
        Assert.Throws<ArgumentException>(() => generator.FromEquirectangular(new CubeTexture()));
        using var target = generator.FromScene(scene);
        scene.Background = target.Texture;
        Assert.Throws<InvalidOperationException>(() => foreign.Render(scene, new PerspectiveCamera()));
    }

    [Fact]
    public void NestedCaptureWaitsForPixelsAndRejectsSharedMaterialFeedback()
    {
        using var rig = new ThreeTestRig();
        using var generator = new PMREMGenerator(rig.Renderer);
        var input = new Texture();
        var inner = new Scene { Background = input };
        using var first = generator.FromScene(inner, size: 16);
        var outer = new Scene { Background = first.Texture };
        using var second = generator.FromScene(outer, size: 16);
        var scene = new Scene { Background = second.Texture };
        var camera = new PerspectiveCamera();
        rig.RenderWarm(scene, camera);
        Assert.False(first.IsReady);
        Assert.False(second.IsReady);
        inner.Background = new Color(0xff0000);
        rig.Frame();
        Assert.True(first.IsReady && second.IsReady);
        Assert.True(rig.Centre[0] > 220);
        var material = new MeshBasicMaterial { Map = second.Texture };
        var geometry = new BoxGeometry();
        scene.Add(new Mesh(geometry, material));
        inner.Add(new Mesh(geometry, material));
        first.Refresh();
        second.Refresh();
        Assert.Throws<InvalidOperationException>(() => rig.Renderer.Render(scene, camera));
        Assert.Equal(0, rig.Renderer.Tracker.WorkBytes);
        material.Map = null;
        rig.Frame();
        Assert.True(second.IsReady);
    }

    [Fact]
    public void IdleTargetIsRebuiltOnFirstRedrawAfterWarning()
    {
        using var rig = new ThreeTestRig();
        using var generator = new PMREMGenerator(rig.Renderer);
        var room = new Scene { Background = new Color(0xff0000) };
        using var target = generator.FromScene(room, size: 16);
        rig.RenderWarm(new Scene { Background = target.Texture }, new PerspectiveCamera());
        Assert.True(target.IsReady);
        for (int i = 0; i <= TextureBudget.IdleRenders; ++i) TextureBudget.Tick();
        rig.Harness.Scene.Host.NotifyMemoryPressure(MemoryPressureLevel.Warning);
        Assert.False(target.IsReady);
        rig.Frame();
        Assert.True(target.IsReady);
        Assert.True(rig.Centre[0] > 220);
    }

    [Fact]
    public void InvalidAtlasSkipsOnlyTheSky()
    {
        using var rig = new ThreeTestRig();
        var input = Panorama();
        input.Mapping = ThreeConstants.CubeUVReflectionMapping;
        var scene = new Scene { Background = input };
        rig.RenderWarm(scene, new PerspectiveCamera());
        Assert.Equal(1, rig.Renderer.Info.Render.Errors);
        Assert.Equal(0, rig.Renderer.Info.Memory.Textures);
        input.Dispose();
    }

    [Theory]
    [InlineData(ThreeConstants.AddOperation)]
    [InlineData(ThreeConstants.MixOperation)]
    public void LegacyCombineUsesTheGeneratedMapOnBlack(int combine)
    {
        using var rig = new ThreeTestRig();
        using var generator = new PMREMGenerator(rig.Renderer);
        var room = new Scene { Background = new Color(0xffffff) };
        using var target = generator.FromScene(room, size: 16);
        var material = new MeshBasicMaterial { Color = new Color(0), EnvMap = target.Texture, Combine = combine };
        (Scene scene, Camera camera, _) = TextureRecordFlowTests.Plane(material);
        rig.RenderWarm(scene, camera);
        Assert.True(rig.Centre[0] > 220);
        material.Combine = ThreeConstants.MultiplyOperation;
        rig.Frame();
        Assert.True(rig.Centre[0] < 5);
    }

    [Fact]
    public void CaptureRefusalIsStableUntilARequestChanges()
    {
        using var rig = new ThreeTestRig(16, 16, parameters: new WebGPURendererParameters { MaxTargetBytes = 512 * 1024 });
        using var generator = new PMREMGenerator(rig.Renderer);
        using var target = generator.FromScene(new Scene(), size: 256);
        target.Prepare();
        var scene = new Scene { Background = target.Texture };
        rig.RenderWarm(scene, new PerspectiveCamera());
        Assert.False(target.IsReady);
        Assert.Equal(1, rig.Renderer.Tracker.BakeAttempts);
        rig.Frame();
        rig.Frame();
        Assert.Equal(1, rig.Renderer.Tracker.BakeAttempts);
        target.Refresh();
        rig.Frame();
        Assert.Equal(2, rig.Renderer.Tracker.BakeAttempts);
        Assert.Equal(0, rig.Renderer.Tracker.WorkBytes);
        using var smaller = generator.FromScene(new Scene(), size: 16);
        scene.Background = smaller.Texture;
        rig.Frame();
        Assert.True(smaller.IsReady);
    }

    [Fact]
    public void SceneCopiesBackgroundAndMaterialsBorrowEnvironments()
    {
        var t = Panorama();
        var scene = new Scene { Background = t, Environment = t };
        var copy = scene.Clone();
        Assert.NotSame(t, copy.Background?.Texture);
        Assert.NotSame(t, copy.Environment);
        Assert.Same(t.Source, copy.Environment!.Source);
        scene.Background = 0xff0000;
        Assert.Equal(new Color(0xff0000), scene.Background?.Color);
        scene.Background = "#ffffff";
        Assert.Equal(new Color(0xffffff), scene.Background?.Color);
        var material = new MeshBasicMaterial { EnvMap = t, Combine = ThreeConstants.AddOperation };
        material.EnvMapRotation.Y = 0.25f;
        var clone = (MeshBasicMaterial)material.Clone();
        Assert.Same(t, clone.EnvMap);
        Assert.Equal(material.EnvMapRotation, clone.EnvMapRotation);
        Assert.Equal(2, clone.Combine);
    }
}
