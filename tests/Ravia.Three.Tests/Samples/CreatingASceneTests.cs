using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Samples;

/// <summary>The M10 "Creating a scene" route (plan F1b B13, F1b-1 scope: macOS headless).</summary>
public sealed class CreatingASceneTests
{
    private static readonly RaviaTestHostOptions s_options = new() { LogicalWidth = 800f, LogicalHeight = 600f, DpiScale = 1f };

    [Fact]
    public void Page_DrawsTheRotatingGreenCube_ThroughThreeView()
    {
        using var page = new CreatingAScene();
        using var harness = new HeadlessHarness(page, 320, 240);
        _ = harness.Controller.StepIfDirty();
        for (int i = 0; i < 3; i++)
        {
            _ = harness.Controller.TickAnimations(1f / 60);
            _ = harness.Controller.StepIfDirty();
        }

        int green = 0;
        for (int i = 0; i < harness.Pixels.Length; i += 4)
        {
            green += harness.Pixels[i] < 40 && harness.Pixels[i + 1] > 200 && harness.Pixels[i + 2] < 40 ? 1 : 0;
        }

        Assert.True(green > 500, $"green pixels: {green}");
        Assert.True(page.Cube.Rotation.X > 0.03f);
        Assert.Equal(1, page.Renderer.Info.Render.DrawCalls);
        Assert.Equal(4, page.Renderer.Info.Render.SampleCount);
    }

    [Fact]
    public void Dispose_StopsTheLoopAndReleasesTheRenderer()
    {
        var page = new CreatingAScene();
        page.Dispose();
        Assert.True(page.Cube.Geometry.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => page.Renderer.Render(new Scene(), new PerspectiveCamera()));
    }

    [Fact]
    public async Task RoutesSwitchToCreatingAScene()
    {
        using RaviaTestHost<M10Routes> host = RaviaTestHost.Create(new M10Routes(), s_options);
        await host.TapAsync(UiTarget.ByKey("route-creating-a-scene"));
        _ = host.AdvanceTime(1f / 60);
        Assert.True(host.Root.ShowsCreatingAScene);
        Assert.False(host.Root.ShowsWireframes);
        Assert.NotNull(await host.FindByKeyAsync("scene-status"));
        Assert.NotNull(await host.FindByKeyAsync("three-view"));

        await host.TapAsync(UiTarget.ByKey("route-seams"));
        _ = host.AdvanceTime(1f / 60);
        Assert.False(host.Root.ShowsCreatingAScene);
    }

    [Fact]
    public void Preview_BuildsThePage()
    {
        using var page = (CreatingAScene)M10CreatingAScenePreviews.CreateCreatingAScene();
        Assert.True(page.Renderer.Antialias);
    }
}
