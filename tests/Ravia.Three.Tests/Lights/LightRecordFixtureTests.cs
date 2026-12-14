using System.Text.Json;
using Ravia.Three.Interop;
using Ravia.Three.Tests.Fixtures;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests.Lights;

/// <summary>
/// Must-fail #1 (plan m10b, record half): the <see cref="RaviaThreeLight"/> records <c>_projectObject</c> writes —
/// colour × intensity, world position, direction from <c>Target.MatrixWorld</c>, cone cosines, ground colour — equal
/// the r186 values of <c>lights.json</c> (a target outside the scene keeps its identity matrix, as in r186).
/// </summary>
public sealed class LightRecordFixtureTests
{
    private static void Near(JsonElement expected, float actual, string what)
    {
        float e = FixtureLoader.F(expected);
        Assert.True(MathF.Abs(e - actual) <= 1e-5f * MathF.Max(1, MathF.Abs(e)), $"{what}: expected {e}, got {actual}");
    }

    private static unsafe void NearV3(JsonElement expected, float* actual, string what)
    {
        for (int i = 0; i < 3; i++)
        {
            Near(expected[i], actual[i], $"{what}[{i}]");
        }
    }

    [Fact]
    public unsafe void Records_MatchR186Fixture()
    {
        var camera = new PerspectiveCamera();
        using var rig = new ThreeTestRig(8, 8, camera: camera);
        int index = 0;
        foreach (JsonElement c in FixtureLoader.Load("lights").GetProperty("cases").EnumerateArray())
        {
            (Scene scene, Light light, _) = FixtureScene.Build(c);
            rig.RenderWarm(scene, camera);
            Assert.Equal(1, rig.Renderer.Writer.LightCount);
            RaviaThreeLight rec = rig.Renderer.Writer.Lights[0];
            JsonElement e = c.GetProperty("expected");
            string what = $"case {index++} ({light.Type})";
            NearV3(e.GetProperty("color"), rec.Color, what + " color");
            Assert.Equal(-1, rec.Shadow);
            switch (light)
            {
                case AmbientLight:
                    Assert.Equal(ThreeAbi.LightAmbient, rec.Kind);
                    break;
                case HemisphereLight:
                    Assert.Equal(ThreeAbi.LightHemisphere, rec.Kind);
                    NearV3(e.GetProperty("direction"), rec.Direction, what + " direction");
                    NearV3(e.GetProperty("ground"), rec.Ground, what + " ground");
                    break;
                case DirectionalLight:
                    Assert.Equal(ThreeAbi.LightDirectional, rec.Kind);
                    NearV3(e.GetProperty("direction"), rec.Direction, what + " direction");
                    break;
                case PointLight point:
                    Assert.Equal(ThreeAbi.LightPoint, rec.Kind);
                    NearV3(e.GetProperty("world"), rec.Position, what + " position");
                    Assert.Equal(point.Distance, rec.Position[3]);
                    Assert.Equal(point.Decay, rec.Direction[3]);
                    break;
                case SpotLight spot:
                    Assert.Equal(ThreeAbi.LightSpot, rec.Kind);
                    NearV3(e.GetProperty("world"), rec.Position, what + " position");
                    NearV3(e.GetProperty("direction"), rec.Direction, what + " direction");
                    Near(e.GetProperty("coneCos"), rec.Cone[0], what + " coneCos");
                    Near(e.GetProperty("penumbraCos"), rec.Cone[1], what + " penumbraCos");
                    Assert.Equal(spot.Distance, rec.Position[3]);
                    Assert.Equal(spot.Decay, rec.Direction[3]);
                    break;
            }
        }

        Assert.Equal(40, index);
    }

    [Fact]
    public void UnknownLightSubclass_WritesNoRecord()
    {
        var camera = new PerspectiveCamera();
        using var rig = new ThreeTestRig(8, 8, camera: camera);
        var scene = new Scene();
        scene.Add(new CustomLight());
        scene.Add(new AmbientLight());
        rig.RenderWarm(scene, camera);
        Assert.Equal(1, rig.Renderer.Writer.LightCount);
        Assert.Equal(0, rig.Renderer.Info.Render.Errors);
    }

    private sealed class CustomLight : Light
    {
        public override string Type => "CustomLight";
    }
}
