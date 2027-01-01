using Ravia.Host;
using Ravia.Samples.M10.Shared;
using Ravia.Three.Tests.Components;
using Xunit;
using E = global::Ravia.Three.Components;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>The M10b "Lights &amp; materials" route (plan A13): 24 lit spheres, animated lights, tone/exposure/fog buttons.</summary>
public sealed class LightsMaterialsTests
{
    [Fact]
    public void Page_DrawsTheGrid_AndAnimatesTheLights()
    {
        var page = new LightsMaterials();
        using var rig = new CanvasTestRig<LightsMaterials>(page, 480, 640);
        for (int i = 0; i < 4; i++)
        {
            _ = rig.Frame();
        }

        E.ThreeState state = page.Canvas!.State!;
        Assert.Equal(3 + (LightsMaterials.Rows * LightsMaterials.Columns), state.Scene.Children.Count);
        Assert.Equal(24, state.Renderer.Info.Render.DrawCalls);
        Assert.Equal(0, state.Renderer.Info.Render.Errors);
        Assert.True(page.LightFrames >= 2);
        Assert.Equal(ToneMapping.ACESFilmic, state.Renderer.ToneMapping);

        // Lit spheres show many distinct shades (a flat unlit render would show a handful).
        var shades = new HashSet<int>();
        byte[] pixels = rig.Harness.Pixels;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            _ = shades.Add((pixels[i] << 16) | (pixels[i + 1] << 8) | pixels[i + 2]);
        }

        Assert.True(shades.Count > 2000, $"distinct colours: {shades.Count}");
    }

    [Fact]
    public void Buttons_CycleToneMappingExposureAndFog()
    {
        var page = new LightsMaterials();
        using var rig = new CanvasTestRig<LightsMaterials>(page, 320, 480);
        _ = rig.Frame();
        E.ThreeState state = page.Canvas!.State!;
        page.NextToneMapping();
        _ = rig.Frame();
        _ = rig.Frame();
        Assert.Equal(ToneMapping.AgX, state.Renderer.ToneMapping);
        page.NextExposure();
        _ = rig.Frame();
        Assert.Equal(1.6f, state.Renderer.ToneMappingExposure);
        page.NextFog();
        _ = rig.Frame();
        _ = rig.Frame();
        Assert.IsType<Fog>(state.Scene.Fog);
        page.NextFog();
        _ = rig.Frame();
        _ = rig.Frame();
        Assert.IsType<FogExp2>(state.Scene.Fog);
        page.NextFog();
        _ = rig.Frame();
        _ = rig.Frame();
        Assert.Null(state.Scene.Fog);
        for (int i = 0; i < 6; i++)
        {
            page.NextToneMapping();
        }

        _ = rig.Frame();
        _ = rig.Frame();
        Assert.Equal(ToneMapping.ACESFilmic, state.Renderer.ToneMapping);
    }

    [Fact]
    public void Pause_SwitchesToDemand_AndIdles()
    {
        var page = new LightsMaterials();
        using var rig = new CanvasTestRig<LightsMaterials>(page, 320, 480);
        _ = rig.Frame();
        _ = rig.Frame();
        page.TogglePaused();
        _ = rig.RunUntilIdle();
        Assert.True(page.Paused);
        Assert.True(rig.IsIdle);
        long frames = page.Canvas!.State!.FrameCount;
        page.NextFog();
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 1, page.Canvas.State.FrameCount);
        Assert.Equal(FrameStepKind.Idle, rig.Frame());
    }

    [Fact]
    public void Routes_ShowLightsMaterials()
    {
        var routes = new M10Routes();
        using var rig = new CanvasTestRig<M10Routes>(routes, 320, 240);
        routes.ShowLightsMaterials();
        _ = rig.Frame();
        Assert.True(routes.ShowsLightsMaterials);
        Assert.NotNull(M10LightsMaterialsPreviews.CreateLightsMaterials());
    }
}
