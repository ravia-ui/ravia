using Xunit;

namespace Ravia.Three.Tests.Components;

public sealed class ShadowElementsTests
{
    [Fact]
    public void ChangesCoalesceAndClearingTheMapPreservesScalarValues()
    {
        var page = new LitScene { Shadows = true, Filter = ShadowMapType.PCFSoft, Bias = -0.003f, Pattern = new Texture() };
        using var rig = new CanvasTestRig<LitScene>(page);
        _ = rig.RunUntilIdle();
        var state = page.Canvas!.State!;
        Assert.True(rig.IsIdle);
        Assert.True(state.Renderer.ShadowMap.Enabled);
        Assert.Equal(ShadowMapType.PCF, state.Renderer.ShadowMap.Type);
        SpotLight light = page.Spot!.Object;
        Assert.Same(page.Pattern, light.Map);
        Assert.True(light.CastShadow);
        Assert.Equal(0.9f, light.Shadow.Focus);
        Assert.Equal(1.25f, light.Shadow.Aspect);
        Assert.Equal(0.2f, light.Shadow.Camera.Near);
        Assert.Equal(4, light.Shadow.BlurSamples);
        Assert.Equal(new Vector2(128, 128), light.Shadow.MapSize);
        long frames = state.FrameCount;
        page.Set(p =>
        {
            p.Filter = ShadowMapType.VSM;
            p.Bias = null;
            p.Pattern = null;
        });
        _ = rig.RunUntilIdle();
        Assert.Equal(frames + 1, state.FrameCount);
        Assert.True(rig.IsIdle);
        Assert.Same(light, page.Spot.Object);
        Assert.Equal(-0.003f, light.Shadow.Bias);
        Assert.Null(light.Map);
    }
}
