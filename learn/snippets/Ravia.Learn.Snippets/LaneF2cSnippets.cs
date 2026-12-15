using Ravia.Three;

namespace Ravia.Learn.Snippets;

public static class LaneF2cSnippets
{
    public static SpotLight Project(WebGPURenderer renderer, Scene scene, Texture pattern)
    {
        #region Project
        renderer.ShadowMap.Enabled = true;
        renderer.ShadowMap.Type = ShadowMapType.PCF;
        var light = new SpotLight(0xffffff, 100, angle: MathF.PI / 6, penumbra: 1)
        {
            CastShadow = true,
            Map = pattern,
        };
        light.Position.Set(2.5f, 5, 2.5f);
        light.Shadow.MapSize.Set(1024, 1024);
        light.Shadow.Camera.Near = 2;
        light.Shadow.Camera.Far = 10;
        light.Shadow.Bias = -0.003f;
        scene.Add(light);
        return light;
        #endregion
    }
}
