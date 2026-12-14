using System.Text.Json;
using Ravia.Three.Interop;
using Ravia.Three.Tests.Fixtures;
using Xunit;

namespace Ravia.Three.Tests.Materials;

/// <summary>Must-fail #2 (plan m10b): lit material defaults, copy/clone, reflectivity ↔ ior and the packed 192-B records.</summary>
public sealed class LitMaterialTests
{
    private static JsonElement Defaults(string type) => FixtureLoader.Load("materials").GetProperty("defaults").GetProperty(type);

    private static void AssertColor(JsonElement expected, Color actual)
    {
        Assert.Equal(FixtureLoader.F(expected[0]), actual.R, 6);
        Assert.Equal(FixtureLoader.F(expected[1]), actual.G, 6);
        Assert.Equal(FixtureLoader.F(expected[2]), actual.B, 6);
    }

    private static float F(JsonElement d, string name) => FixtureLoader.F(d.GetProperty(name));

    [Fact]
    public void Lambert_Defaults_MatchR186()
    {
        var m = new MeshLambertMaterial();
        JsonElement d = Defaults(m.Type);
        AssertColor(d.GetProperty("color"), m.Color);
        AssertColor(d.GetProperty("emissive"), m.Emissive);
        Assert.Equal(F(d, "emissiveIntensity"), m.EmissiveIntensity);
        Assert.Equal(d.GetProperty("fog").GetBoolean(), m.Fog);
        Assert.Equal(d.GetProperty("flatShading").GetBoolean(), m.FlatShading);
        Assert.Equal(d.GetProperty("wireframe").GetBoolean(), m.Wireframe);
        Assert.Equal(F(d, "reflectivity"), m.Reflectivity);
    }

    [Fact]
    public void Phong_Defaults_MatchR186()
    {
        var m = new MeshPhongMaterial();
        JsonElement d = Defaults(m.Type);
        AssertColor(d.GetProperty("color"), m.Color);
        AssertColor(d.GetProperty("specular"), m.Specular);
        AssertColor(d.GetProperty("emissive"), m.Emissive);
        Assert.Equal(F(d, "shininess"), m.Shininess);
        Assert.Equal(d.GetProperty("fog").GetBoolean(), m.Fog);
    }

    [Fact]
    public void StandardAndPhysical_Defaults_MatchR186()
    {
        var s = new MeshStandardMaterial();
        JsonElement d = Defaults(s.Type);
        AssertColor(d.GetProperty("color"), s.Color);
        Assert.Equal(F(d, "roughness"), s.Roughness);
        Assert.Equal(F(d, "metalness"), s.Metalness);
        Assert.Equal(F(d, "envMapIntensity"), s.EnvMapIntensity);
        AssertColor(d.GetProperty("emissive"), s.Emissive);

        var p = new MeshPhysicalMaterial();
        JsonElement e = Defaults(p.Type);
        Assert.Equal(F(e, "clearcoat"), p.Clearcoat);
        Assert.Equal(F(e, "clearcoatRoughness"), p.ClearcoatRoughness);
        Assert.Equal(F(e, "sheen"), p.Sheen);
        Assert.Equal(F(e, "sheenRoughness"), p.SheenRoughness);
        AssertColor(e.GetProperty("sheenColor"), p.SheenColor);
        Assert.Equal(F(e, "specularIntensity"), p.SpecularIntensity);
        AssertColor(e.GetProperty("specularColor"), p.SpecularColor);
        Assert.Equal(F(e, "ior"), p.Ior);
        Assert.Equal(F(e, "reflectivity"), p.Reflectivity, 6);
        Assert.Equal(F(e, "transmission"), p.Transmission);
        Assert.Equal(F(e, "roughness"), p.Roughness);
    }

    [Fact]
    public void ToonMatcapNormalBasic_Defaults_MatchR186()
    {
        var t = new MeshToonMaterial();
        AssertColor(Defaults(t.Type).GetProperty("color"), t.Color);
        AssertColor(Defaults(t.Type).GetProperty("emissive"), t.Emissive);
        var mc = new MeshMatcapMaterial();
        AssertColor(Defaults(mc.Type).GetProperty("color"), mc.Color);
        Assert.Equal(Defaults(mc.Type).GetProperty("flatShading").GetBoolean(), mc.FlatShading);
        Assert.True(mc.Fog);

        // Classic three.js MeshNormalMaterial has no fog property; r186 node materials default it to true (plan A9).
        Assert.Equal(JsonValueKind.Null, Defaults("MeshNormalMaterial").GetProperty("fog").ValueKind);
        Assert.True(new MeshNormalMaterial().Fog);
        Assert.True(new MeshBasicMaterial().Fog);
    }

    [Fact]
    public void Reflectivity_And_Ior_ConvertAsR186()
    {
        foreach (JsonElement c in FixtureLoader.Load("materials").GetProperty("ior").EnumerateArray())
        {
            var m = new MeshPhysicalMaterial { Ior = FixtureLoader.F(c.GetProperty("ior")) };
            Assert.Equal(FixtureLoader.F(c.GetProperty("reflectivity")), m.Reflectivity, 5);
            m.Reflectivity = FixtureLoader.F(c.GetProperty("setReflectivity"));
            Assert.Equal(FixtureLoader.F(c.GetProperty("iorFromReflectivity")), m.Ior, 4);
        }
    }

    [Fact]
    public void Physical_FeatureCrossingZero_BumpsVersion_OtherParametersDoNot()
    {
        var m = new MeshPhysicalMaterial();
        int v = m.Version;
        m.Roughness = 0.2f;
        m.Color = 0xff0000;
        m.Clearcoat = 0.5f;
        Assert.Equal(v + 1, m.Version);
        m.Clearcoat = 0.7f;
        Assert.Equal(v + 1, m.Version);
        m.Sheen = 1;
        m.Transmission = 1;
        m.Iridescence = 1;
        m.Anisotropy = 1;
        m.Dispersion = 1;
        Assert.Equal(v + 6, m.Version);
        m.FlatShading = true;
        Assert.Equal(v + 7, m.Version);
    }

    [Fact]
    public void CopyAndClone_CarryEveryLitParameter()
    {
        var p = new MeshPhysicalMaterial
        {
            Color = 0x123456,
            Emissive = 0x220011,
            EmissiveIntensity = 2,
            Roughness = 0.3f,
            Metalness = 0.7f,
            EnvMapIntensity = 0.5f,
            Clearcoat = 1,
            ClearcoatRoughness = 0.2f,
            Ior = 2,
            Sheen = 0.5f,
            SheenRoughness = 0.4f,
            SheenColor = 0xff00ff,
            SpecularIntensity = 0.6f,
            SpecularColor = 0x00ff00,
            Transmission = 0.1f,
            Thickness = 2,
            AttenuationDistance = 3,
            AttenuationColor = 0x0000ff,
            Iridescence = 0.2f,
            IridescenceIOR = 1.4f,
            Anisotropy = 0.3f,
            AnisotropyRotation = 1,
            Dispersion = 0.4f,
            FlatShading = true,
            Wireframe = true,
            WireframeLinewidth = 2,
            Fog = false,
        };
        MeshPhysicalMaterial c = p.Clone();
        Assert.Equal(p.Color, c.Color);
        Assert.Equal(p.Emissive, c.Emissive);
        Assert.Equal(2, c.EmissiveIntensity);
        Assert.Equal((0.3f, 0.7f, 0.5f), (c.Roughness, c.Metalness, c.EnvMapIntensity));
        Assert.Equal((1f, 0.2f, 2f), (c.Clearcoat, c.ClearcoatRoughness, c.Ior));
        Assert.Equal((0.5f, 0.4f), (c.Sheen, c.SheenRoughness));
        Assert.Equal(p.SheenColor, c.SheenColor);
        Assert.Equal(p.SpecularColor, c.SpecularColor);
        Assert.Equal(p.AttenuationColor, c.AttenuationColor);
        Assert.Equal((0.6f, 0.1f, 2f, 3f), (c.SpecularIntensity, c.Transmission, c.Thickness, c.AttenuationDistance));
        Assert.Equal((0.2f, 1.4f, 0.3f, 1f, 0.4f), (c.Iridescence, c.IridescenceIOR, c.Anisotropy, c.AnisotropyRotation, c.Dispersion));
        Assert.True(c.FlatShading && c.Wireframe && !c.Fog);
        Assert.Equal(2, c.WireframeLinewidth);
        Assert.Equal("MeshPhysicalMaterial", c.Type);

        var ph = new MeshPhongMaterial { Specular = 0x334455, Shininess = 7, Reflectivity = 0.2f, RefractionRatio = 0.5f, Emissive = 0x010203 }.Clone();
        Assert.Equal(new Color(0x334455), ph.Specular);
        Assert.Equal((7f, 0.2f, 0.5f), (ph.Shininess, ph.Reflectivity, ph.RefractionRatio));
        var la = new MeshLambertMaterial { Emissive = 0x111111, EmissiveIntensity = 3, FlatShading = true, Fog = false, Reflectivity = 0.3f }.Clone();
        Assert.Equal((3f, true, false, 0.3f), (la.EmissiveIntensity, la.FlatShading, la.Fog, la.Reflectivity));
        var to = new MeshToonMaterial { Color = 0x445566, Emissive = 0x010101, Wireframe = true, Fog = false }.Clone();
        Assert.Equal(new Color(0x445566), to.Color);
        Assert.True(to.Wireframe && !to.Fog);
        var mc = new MeshMatcapMaterial { Color = 0x778899, FlatShading = true, Fog = false }.Clone();
        Assert.Equal(new Color(0x778899), mc.Color);
        Assert.True(mc.FlatShading && !mc.Fog);
        var n = new MeshNormalMaterial { Fog = false }.Clone();
        Assert.False(n.Fog);
    }

    private static unsafe float[] Params(in RaviaThreeMaterialRecord r)
    {
        float[] p = new float[36];
        fixed (float* src = r.Params)
        {
            new ReadOnlySpan<float>(src, 36).CopyTo(p);
        }

        return p;
    }

    private static RaviaThreeMaterialRecord Pack(Material m)
    {
        Assert.True(MaterialRecordBuilder.TryBuild(m, out RaviaThreeMaterialRecord record));
        return record;
    }

    private static void AssertRgb(float[] p, int at, Color c, float scale = 1)
    {
        Assert.Equal(c.R * scale, p[at], 6);
        Assert.Equal(c.G * scale, p[at + 1], 6);
        Assert.Equal(c.B * scale, p[at + 2], 6);
    }

    [Fact]
    public void PackedRecords_UsePlanLayoutPerKind()
    {
        var emissive = new Color(0x336699);
        var lambert = new MeshLambertMaterial { Emissive = emissive, EmissiveIntensity = 2, FlatShading = true };
        RaviaThreeMaterialRecord r = Pack(lambert);
        Assert.Equal(ThreeAbi.MaterialLambert, r.Kind);
        Assert.NotEqual(0u, r.Flags & ThreeAbi.MatFog);
        Assert.NotEqual(0u, r.Flags & ThreeAbi.MatFlatShading);
        float[] p = Params(r);
        AssertRgb(p, 0, emissive, 2);
        Assert.All(p[3..], v => Assert.Equal(0f, v));

        var phong = new MeshPhongMaterial { Specular = 0x445566, Shininess = 12, Fog = false };
        r = Pack(phong);
        Assert.Equal(ThreeAbi.MaterialPhong, r.Kind);
        Assert.Equal(0u, r.Flags & ThreeAbi.MatFog);
        p = Params(r);
        AssertRgb(p, 4, phong.Specular);
        Assert.Equal(12f, p[7]);

        var standard = new MeshStandardMaterial { Roughness = 0.3f, Metalness = 0.6f, Emissive = emissive };
        r = Pack(standard);
        Assert.Equal(ThreeAbi.MaterialStandard, r.Kind);
        p = Params(r);
        AssertRgb(p, 0, emissive);
        Assert.Equal((0.3f, 0.6f), (p[8], p[9]));
        Assert.All(p[10..], v => Assert.Equal(0f, v));

        var physical = new MeshPhysicalMaterial
        {
            Roughness = 0.2f,
            Metalness = 0.1f,
            Clearcoat = 0.9f,
            ClearcoatRoughness = 0.15f,
            Sheen = 0.7f,
            SheenRoughness = 0.4f,
            SheenColor = 0xff8800,
            SpecularIntensity = 0.5f,
            SpecularColor = 0x00ff66,
            Ior = 2.3f,
        };
        r = Pack(physical);
        Assert.Equal(ThreeAbi.MaterialPhysical, r.Kind);
        p = Params(r);
        Assert.Equal((0.2f, 0.1f, 0.9f, 0.15f, 0.7f, 0.4f), (p[8], p[9], p[12], p[13], p[14], p[15]));
        AssertRgb(p, 16, physical.SheenColor);
        Assert.Equal(0.5f, p[20]);
        AssertRgb(p, 21, physical.SpecularColor);
        Assert.Equal(2.3f, p[24]);
        Assert.All(p[25..], v => Assert.Equal(0f, v));

        Assert.Equal(ThreeAbi.MaterialToon, Pack(new MeshToonMaterial { Emissive = emissive }).Kind);
        AssertRgb(Params(Pack(new MeshToonMaterial { Emissive = emissive })), 0, emissive);
        r = Pack(new MeshMatcapMaterial { Color = 0x808080 });
        Assert.Equal(ThreeAbi.MaterialMatcap, r.Kind);
        Assert.All(Params(r), v => Assert.Equal(0f, v));

        // Basic and Normal carry the fog flag too (r186 node materials); Depth is never fogged.
        Assert.NotEqual(0u, Pack(new MeshBasicMaterial()).Flags & ThreeAbi.MatFog);
        Assert.NotEqual(0u, Pack(new MeshNormalMaterial()).Flags & ThreeAbi.MatFog);
        Assert.Equal(0u, Pack(new MeshDepthMaterial()).Flags & ThreeAbi.MatFog);
    }

    [Fact]
    public void PackedDefaults_MatchR186Defaults()
    {
        JsonElement phong = Defaults("MeshPhongMaterial");
        float[] p = Params(Pack(new MeshPhongMaterial()));
        Assert.Equal(FixtureLoader.F(phong.GetProperty("specular")[0]), p[4], 6);
        Assert.Equal(F(phong, "shininess"), p[7]);
        JsonElement physical = Defaults("MeshPhysicalMaterial");
        p = Params(Pack(new MeshPhysicalMaterial()));
        Assert.Equal((F(physical, "roughness"), F(physical, "metalness")), (p[8], p[9]));
        Assert.Equal((F(physical, "sheenRoughness"), F(physical, "specularIntensity"), F(physical, "ior")), (p[15], p[20], p[24]));
        Assert.Equal(FixtureLoader.F(physical.GetProperty("specularColor")[1]), p[22], 6);
    }
}
