using Xunit;

namespace Ravia.Three.Tests.Materials;

/// <summary>
/// Material map properties (plan m10b F2b D7, must-fail #1): r186 defaults, copy by reference, version bump on map
/// presence only, and <see cref="Material.Dispose"/> never disposing textures.
/// </summary>
public sealed class MaterialMapTests
{
    [Fact]
    public void SettingAMap_BumpsVersionOnPresenceChangeOnly()
    {
        var m = new MeshStandardMaterial();
        var a = new Texture();
        var b = new Texture();
        int v0 = m.Version;

        m.Map = a;
        Assert.Equal(v0 + 1, m.Version);
        m.Map = b; // swap: same pipeline, reaches the GPU through the per-frame maps record
        Assert.Equal(v0 + 1, m.Version);
        m.Map = b;
        Assert.Equal(v0 + 1, m.Version);
        m.Map = null;
        Assert.Equal(v0 + 2, m.Version);
        m.Map = null;
        Assert.Equal(v0 + 2, m.Version);
    }

    [Fact]
    public void NormalMapType_IsAPipelineKey()
    {
        var m = new MeshPhongMaterial();
        Assert.Equal(NormalMapType.TangentSpace, m.NormalMapType);
        int v0 = m.Version;
        m.NormalMapType = NormalMapType.ObjectSpace;
        Assert.Equal(v0 + 1, m.Version);
        m.NormalMapType = NormalMapType.ObjectSpace;
        Assert.Equal(v0 + 1, m.Version);
    }

    [Fact]
    public void MapScalars_HaveR186DefaultsAndCopy()
    {
        var s = new MeshStandardMaterial
        {
            BumpScale = 2,
            DisplacementScale = 0.4f,
            DisplacementBias = -0.1f,
            AoMapIntensity = 0.5f,
            LightMapIntensity = 3,
            NormalMapType = NormalMapType.ObjectSpace,
        };
        s.NormalScale.Set(0.8f, -0.8f);
        var copy = new MeshStandardMaterial();
        copy.Copy(s);
        Assert.Equal(2, copy.BumpScale);
        Assert.Equal(0.4f, copy.DisplacementScale);
        Assert.Equal(-0.1f, copy.DisplacementBias);
        Assert.Equal(0.5f, copy.AoMapIntensity);
        Assert.Equal(3, copy.LightMapIntensity);
        Assert.Equal(NormalMapType.ObjectSpace, copy.NormalMapType);
        Assert.Equal(new Vector2(0.8f, -0.8f), copy.NormalScale);

        // NormalScale is a value: the copy does not alias the source's vector.
        s.NormalScale.Set(1, 1);
        Assert.Equal(new Vector2(0.8f, -0.8f), copy.NormalScale);

        var p = new MeshPhysicalMaterial();
        Assert.Equal(new Vector2(1, 1), p.ClearcoatNormalScale);
        p.ClearcoatNormalScale.Set(2, 3);
        Assert.Equal(new Vector2(2, 3), p.Clone().ClearcoatNormalScale);
    }

    [Fact]
    public void Copy_BumpsVersionWhenMapPresenceChanges()
    {
        var withMap = new MeshBasicMaterial { Map = new Texture() };
        var target = new MeshBasicMaterial();
        int v0 = target.Version;
        target.Copy(withMap);
        Assert.Same(withMap.Map, target.Map);
        Assert.Equal(v0 + 1, target.Version);
    }

    [Fact]
    public void Dispose_NeverDisposesMaps()
    {
        var tex = new Texture();
        var gradient = new DataTexture(new byte[] { 80, 160, 255 }, 3, 1, ThreeConstants.RedFormat);
        var toon = new MeshToonMaterial { Map = tex, GradientMap = gradient, AlphaMap = tex };
        toon.Dispose();
        Assert.True(toon.IsDisposed);
        Assert.False(tex.IsDisposed);
        Assert.False(gradient.IsDisposed);
        Assert.Same(gradient, toon.GradientMap);
    }

    [Fact]
    public void MatcapAndDepthAndNormal_StoreTheirMaps()
    {
        var tex = new Texture();
        var matcap = new MeshMatcapMaterial { Matcap = tex, NormalMap = tex, BumpMap = tex, DisplacementMap = tex, AlphaMap = tex, Map = tex };
        Assert.Same(tex, matcap.Clone().Matcap);

        var depth = new MeshDepthMaterial { Map = tex, AlphaMap = tex, DisplacementMap = tex, DisplacementScale = 2, DisplacementBias = 1 };
        MeshDepthMaterial d2 = depth.Clone();
        Assert.Same(tex, d2.DisplacementMap);
        Assert.Equal(2, d2.DisplacementScale);
        Assert.Equal(1, d2.DisplacementBias);

        var normal = new MeshNormalMaterial { NormalMap = tex, BumpMap = tex, BumpScale = 3 };
        normal.NormalScale.Set(2, 2);
        MeshNormalMaterial n2 = normal.Clone();
        Assert.Same(tex, n2.NormalMap);
        Assert.Equal(3, n2.BumpScale);
        Assert.Equal(new Vector2(2, 2), n2.NormalScale);
    }

    [Fact]
    public void Physical_StoresTierTwoMaps()
    {
        var tex = new Texture();
        var p = new MeshPhysicalMaterial
        {
            AnisotropyMap = tex,
            IridescenceMap = tex,
            IridescenceThicknessMap = tex,
            TransmissionMap = tex,
            ThicknessMap = tex,
            ClearcoatMap = tex,
            ClearcoatRoughnessMap = tex,
            ClearcoatNormalMap = tex,
            SheenColorMap = tex,
            SheenRoughnessMap = tex,
            SpecularIntensityMap = tex,
            SpecularColorMap = tex,
        };
        MeshPhysicalMaterial c = p.Clone();
        Assert.Same(tex, c.AnisotropyMap);
        Assert.Same(tex, c.ThicknessMap);
        Assert.Same(tex, c.SpecularColorMap);
    }
}
