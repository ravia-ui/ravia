using System.Text.Json;
using Ravia.Three.Tests.Fixtures;
using Xunit;

namespace Ravia.Three.Tests.Lights;

/// <summary>Must-fail #1 (plan m10b, CPU half): light defaults, power, copy/clone and world transforms equal three.js r186.</summary>
public sealed class LightTests
{
    private static JsonElement Defaults(string key) => FixtureLoader.Load("lights").GetProperty("defaults").GetProperty(key);

    private static void AssertV3(JsonElement expected, in Vector3 actual, int precision = 5)
    {
        Assert.Equal(FixtureLoader.F(expected[0]), actual.X, precision);
        Assert.Equal(FixtureLoader.F(expected[1]), actual.Y, precision);
        Assert.Equal(FixtureLoader.F(expected[2]), actual.Z, precision);
    }

    [Fact]
    public void Defaults_MatchR186()
    {
        (string Key, Light Light)[] all =
        [
            ("ambient", new AmbientLight()), ("hemisphere", new HemisphereLight()), ("directional", new DirectionalLight()),
            ("point", new PointLight()), ("spot", new SpotLight()),
        ];
        foreach ((string key, Light light) in all)
        {
            JsonElement d = Defaults(key);
            Assert.Equal(d.GetProperty("type").GetString(), light.Type);
            Assert.Equal(FixtureLoader.F(d.GetProperty("intensity")), light.Intensity);
            Assert.Equal(new Color(1, 1, 1), light.Color);
            AssertV3(d.GetProperty("position"), light.Position);
            Assert.Equal(d.GetProperty("castShadow").GetBoolean(), light.CastShadow);
        }

        Assert.Equal(new Color(1, 1, 1), new HemisphereLight().GroundColor);
        var point = new PointLight();
        Assert.Equal((0f, 2f), (point.Distance, point.Decay));
        Assert.Equal(FixtureLoader.F(Defaults("point").GetProperty("power")), point.Power, 5);
        var spot = new SpotLight();
        Assert.Equal(FixtureLoader.F(Defaults("spot").GetProperty("angle")), spot.Angle, 6);
        Assert.Equal((0f, 0f, 2f), (spot.Distance, spot.Penumbra, spot.Decay));
        Assert.Equal(FixtureLoader.F(Defaults("spot").GetProperty("power")), spot.Power, 5);
        Assert.Equal(new Vector3(0, 0, 0), new DirectionalLight().Target.Position);
    }

    [Fact]
    public void Power_RoundTrips()
    {
        var point = new PointLight { Power = 100 };
        Assert.Equal(100 / (4 * MathF.PI), point.Intensity, 6);
        var spot = new SpotLight { Power = 100 };
        Assert.Equal(100 / MathF.PI, spot.Intensity, 6);
    }

    [Fact]
    public void Fixture_WorldPositionsAndColours_MatchR186()
    {
        foreach (JsonElement c in FixtureLoader.Load("lights").GetProperty("cases").EnumerateArray())
        {
            (Scene scene, Light light, Object3D? target) = FixtureScene.Build(c);
            scene.UpdateMatrixWorld();
            Vector3 world = default;
            world.SetFromMatrixPosition(light.MatrixWorld);
            JsonElement e = c.GetProperty("expected");
            AssertV3(e.GetProperty("world"), world, 4);
            Color scaled = light.Color;
            scaled.MultiplyScalar(light.Intensity);
            Assert.Equal(FixtureLoader.F(e.GetProperty("color")[0]), scaled.R, 4);
            Assert.Equal(FixtureLoader.F(e.GetProperty("color")[2]), scaled.B, 4);
            if (e.GetProperty("power").ValueKind == JsonValueKind.Number)
            {
                float power = light is PointLight p ? p.Power : ((SpotLight)light).Power;
                Assert.Equal(FixtureLoader.F(e.GetProperty("power")), power, 3);
            }

            _ = target;
        }
    }

    [Fact]
    public void LookAt_PointsLikeACamera_AndCopyCarriesTargets()
    {
        var light = new DirectionalLight(0xff0000, 2);
        light.Target.Position.Set(1, 2, 3);
        light.Position.Set(4, 5, 6);
        DirectionalLight clone = light.Clone();
        Assert.Equal(new Vector3(1, 2, 3), clone.Target.Position);
        Assert.NotSame(light.Target, clone.Target);
        Assert.Equal(new Color(0xff0000), clone.Color);
        Assert.Equal(2, clone.Intensity);

        var spot = new SpotLight(0x00ff00, 3, 10, 0.5f, 0.25f, 1);
        spot.Target.Position.Set(-1, 0, 0);
        SpotLight s2 = spot.Clone();
        Assert.Equal((10f, 0.5f, 0.25f, 1f), (s2.Distance, s2.Angle, s2.Penumbra, s2.Decay));
        Assert.Equal(new Vector3(-1, 0, 0), s2.Target.Position);
        var hemi = new HemisphereLight(0xff0000, 0x0000ff, 0.5f).Clone();
        Assert.Equal(new Color(0x0000ff), hemi.GroundColor);
        var point = new PointLight(0xffffff, 4, 7, 1).Clone();
        Assert.Equal((4f, 7f, 1f), (point.Intensity, point.Distance, point.Decay));
        Assert.Equal("AmbientLight", new AmbientLight(0x404040).Clone().Type);

        var cam = new PerspectiveCamera();
        cam.LookAt(1, 0, 0);
        var dir = new DirectionalLight();
        dir.Position.Set(0, 0, 0);
        dir.LookAt(1, 0, 0);
        Assert.Equal(cam.Quaternion.X, dir.Quaternion.X, 6);
        Assert.Equal(cam.Quaternion.W, dir.Quaternion.W, 6);

        light.Dispose();
        Assert.True(light.IsDisposed);
    }

    [Fact]
    public void Fog_DefaultsCopyClone()
    {
        var fog = new Fog(0x202020);
        Assert.Equal((1f, 1000f), (fog.Near, fog.Far));
        var exp = new FogExp2(0x101010);
        Assert.Equal(0.00025f, exp.Density);
        var scene = new Scene { Fog = new Fog(0x333333, 2, 9) { Name = "f" } };
        Scene copy = scene.Clone();
        Fog f = Assert.IsType<Fog>(copy.Fog);
        Assert.NotSame(scene.Fog, f);
        Assert.Equal((2f, 9f, "f"), (f.Near, f.Far, f.Name));
        Assert.Equal(new Color(0x333333), f.Color);
        FogExp2 e2 = new FogExp2(0x111111, 0.5f).Clone();
        Assert.Equal(0.5f, e2.Density);
    }
}

/// <summary>Builds the r186 <c>lights.json</c> case scenes exactly as <c>dump-fixtures.mjs</c>.</summary>
internal static class FixtureScene
{
    public static (Scene Scene, Light Light, Object3D? Target) Build(JsonElement c)
    {
        string kind = c.GetProperty("kind").GetString()!;
        var color = new Color(c.GetProperty("hex").GetInt32());
        float intensity = FixtureLoader.F(c.GetProperty("intensity"));
        float distance = FixtureLoader.F(c.GetProperty("distance"));
        float decay = FixtureLoader.F(c.GetProperty("decay"));
        Light light = kind switch
        {
            "Ambient" => new AmbientLight(color, intensity),
            "Hemisphere" => new HemisphereLight(color, new Color(c.GetProperty("ground").GetInt32()), intensity),
            "Directional" => new DirectionalLight(color, intensity),
            "Point" => new PointLight(color, intensity, distance, decay),
            _ => new SpotLight(color, intensity, distance, FixtureLoader.F(c.GetProperty("angle")), FixtureLoader.F(c.GetProperty("penumbra")), decay),
        };
        var scene = new Scene();
        var parent = new Group();
        parent.Position.Copy(FixtureLoader.V3(c.GetProperty("parentPosition")));
        parent.Rotation.Copy(FixtureLoader.E4(c.GetProperty("parentRotation")));
        scene.Add(parent);
        light.Position.Copy(FixtureLoader.V3(c.GetProperty("position")));
        parent.Add(light);
        Object3D? target = light switch
        {
            DirectionalLight d => d.Target,
            SpotLight s => s.Target,
            _ => null,
        };
        if (target is not null)
        {
            target.Position.Copy(FixtureLoader.V3(c.GetProperty("target")));
            if (c.GetProperty("targetInScene").GetBoolean())
            {
                scene.Add(target);
            }
        }

        return (scene, light, target);
    }
}
