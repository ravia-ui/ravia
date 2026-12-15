using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Components;

public sealed class EnvironmentElementsTests
{
    [Fact]
    public void MountedSceneUpdatesOnceAndClearsBorrowedEnvironmentBindings()
    {
        var input = EnvironmentFlowTests.Panorama();
        var page = new EnvironmentScene();
        using var rig = new CanvasTestRig<EnvironmentScene>(page);
        _ = rig.RunUntilIdle();
        page.Update(input, .4f);
        _ = rig.RunUntilIdle();
        var state = page.Canvas!.State!;
        Scene scene = state.Scene;
        Assert.Same(input, scene.Background?.Texture);
        Assert.Same(input, scene.Environment);
        Assert.Equal(.4f, scene.EnvironmentRotation.Y);
        Assert.Equal(.4f, scene.BackgroundRotation.Y);
        Assert.Equal(.3f, scene.BackgroundBlurriness);
        Assert.Equal(.7f, scene.BackgroundIntensity);
        Assert.Equal(.6f, scene.EnvironmentIntensity);
        var basic = Assert.IsType<MeshBasicMaterial>(((Mesh)scene.Children[0]).Material);
        Assert.Equal(ThreeConstants.AddOperation, basic.Combine);
        Assert.Equal(.75f, basic.Reflectivity);
        Assert.Equal(.9f, basic.RefractionRatio);
        foreach (Texture? t in Overrides(scene)) Assert.Same(input, t);
        var frames = state.FrameCount;
        page.Update(input, .4f);
        _ = rig.RunUntilIdle();
        Assert.Equal(frames, state.FrameCount);
        page.Update(null, .8f);
        _ = rig.RunUntilIdle();
        Assert.Null(scene.Background);
        Assert.Null(scene.Environment);
        Assert.Equal(.8f, basic.EnvMapRotation.Y);
        foreach (Texture? t in Overrides(scene)) Assert.Null(t);
        Assert.False(input.IsDisposed);
        input.Dispose();
    }

    private static IEnumerable<Texture?> Overrides(Scene scene)
    {
        for (int i = 0; i < scene.Children.Count; i++)
            yield return ((Mesh)scene.Children[i]).Material switch
            {
                MeshBasicMaterial m => m.EnvMap,
                MeshLambertMaterial m => m.EnvMap,
                MeshPhongMaterial m => m.EnvMap,
                MeshStandardMaterial m => m.EnvMap,
                _ => throw new InvalidOperationException()
            };
    }
}
