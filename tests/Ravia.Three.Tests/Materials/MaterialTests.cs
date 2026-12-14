// Defaults checked against three.js r186 (src/materials/Material.js, MeshBasicMaterial.js, MeshNormalMaterial.js,
// MeshDepthMaterial.js), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md. three.js has no material unit suite with assertions.

using Xunit;

namespace Ravia.Three.Tests.Materials;

public sealed class MaterialTests
{
    private static void AssertBaseDefaults(Material m)
    {
        Assert.Equal(string.Empty, m.Name);
        Assert.Equal(Blending.NormalBlending, m.Blending);
        Assert.Equal(Side.Front, m.Side);
        Assert.False(m.VertexColors);
        Assert.Equal(1, m.Opacity);
        Assert.False(m.Transparent);
        Assert.Equal(DepthFunc.LessEqual, m.DepthFunc);
        Assert.True(m.DepthTest);
        Assert.True(m.DepthWrite);
        Assert.True(m.ColorWrite);
        Assert.False(m.PolygonOffset);
        Assert.Equal(0, m.PolygonOffsetFactor);
        Assert.Equal(0, m.PolygonOffsetUnits);
        Assert.False(m.Dithering);
        Assert.False(m.AlphaToCoverage);
        Assert.False(m.PremultipliedAlpha);
        Assert.False(m.ForceSinglePass);
        Assert.True(m.Visible);
        Assert.True(m.ToneMapped);
        Assert.Equal(0, m.AlphaTest);
        Assert.Null(m.UserData);
        Assert.Equal(0, m.Version);
        Assert.False(m.IsDisposed);
    }

    [Fact]
    public void MaterialDefaults()
    {
        var m = new Material();
        AssertBaseDefaults(m);
        Assert.Equal("Material", m.Type);
        Assert.True(new Material().Id > m.Id);
        Assert.Equal(36, m.Uuid.Length);
        Assert.Same(m.Uuid, m.Uuid);
    }

    [Fact]
    public void MeshBasicMaterialDefaults()
    {
        var m = new MeshBasicMaterial();
        AssertBaseDefaults(m);
        Assert.Equal("MeshBasicMaterial", m.Type);
        Assert.Equal(new Color(0xffffff), m.Color);
        Assert.Equal(1, m.Reflectivity);
        Assert.Equal(0.98f, m.RefractionRatio);
        Assert.False(m.Wireframe);
        Assert.Equal(1, m.WireframeLinewidth);
        Assert.Equal("round", m.WireframeLinecap);
        Assert.Equal("round", m.WireframeLinejoin);
        Assert.True(m.Fog);
    }

    [Fact]
    public void MeshNormalMaterialDefaults()
    {
        var m = new MeshNormalMaterial();
        AssertBaseDefaults(m);
        Assert.Equal("MeshNormalMaterial", m.Type);
        Assert.False(m.Wireframe);
        Assert.Equal(1, m.WireframeLinewidth);
        Assert.False(m.FlatShading);
        Assert.True(m.Fog); // r186 node materials default fog to true (plan m10b A9)
    }

    [Fact]
    public void MeshDepthMaterialDefaults()
    {
        var m = new MeshDepthMaterial();
        AssertBaseDefaults(m);
        Assert.Equal("MeshDepthMaterial", m.Type);
        Assert.Equal(DepthPacking.Basic, m.DepthPacking);
        Assert.False(m.Wireframe);
        Assert.Equal(1, m.WireframeLinewidth);
    }

    [Fact]
    public void NeedsUpdateBumpsVersion()
    {
        var m = new MeshBasicMaterial();
        m.NeedsUpdate = false;
        Assert.Equal(0, m.Version);
        m.NeedsUpdate = true;
        Assert.Equal(1, m.Version);
    }

    [Fact]
    public void AlphaTestBumpsVersionOnlyWhenCrossingZero()
    {
        var m = new Material();
        m.AlphaTest = 0.5f;
        Assert.Equal(1, m.Version);
        m.AlphaTest = 0.7f;
        Assert.Equal(1, m.Version);
        m.AlphaTest = 0;
        Assert.Equal(2, m.Version);
    }

    [Fact]
    public void PipelineKeyPropertiesBumpVersionOnChangeOnly()
    {
        var m = new Material();
        int v = 0;
        m.Side = Side.Double;
        Assert.Equal(++v, m.Version);
        m.Side = Side.Double;
        Assert.Equal(v, m.Version);
        m.Transparent = true;
        Assert.Equal(++v, m.Version);
        m.Blending = Blending.AdditiveBlending;
        Assert.Equal(++v, m.Version);
        m.DepthTest = false;
        Assert.Equal(++v, m.Version);
        m.DepthWrite = false;
        Assert.Equal(++v, m.Version);
        m.DepthFunc = DepthFunc.Greater;
        Assert.Equal(++v, m.Version);
        m.ColorWrite = false;
        Assert.Equal(++v, m.Version);
        m.VertexColors = true;
        Assert.Equal(++v, m.Version);

        // non-key properties do not bump
        m.Opacity = 0.5f;
        m.Visible = false;
        m.PolygonOffset = true;
        m.Name = "x";
        Assert.Equal(v, m.Version);

        var basic = new MeshBasicMaterial();
        basic.Wireframe = true;
        basic.Color = 0xff0000;
        basic.Fog = false;
        Assert.Equal(1, basic.Version);

        var normal = new MeshNormalMaterial();
        normal.Wireframe = true;
        normal.FlatShading = true;
        Assert.Equal(2, normal.Version);

        var depth = new MeshDepthMaterial();
        depth.DepthPacking = DepthPacking.RGBA;
        depth.Wireframe = true;
        Assert.Equal(2, depth.Version);
    }

    [Fact]
    public void ColorIsReturnedByReference()
    {
        var m = new MeshBasicMaterial();
        m.Color = 0xff0000;
        Assert.Equal(new Color(0xff0000), m.Color);
        m.Color.SetRGB(0, 1, 0);
        Assert.Equal(new Color(0, 1, 0), m.Color);
    }

    [Fact]
    public void CopyAndCloneMeshBasicMaterial()
    {
        var userData = new object();
        var source = new MeshBasicMaterial
        {
            Name = "red",
            Side = Side.Back,
            Transparent = true,
            Opacity = 0.25f,
            AlphaTest = 0.1f,
            DepthTest = false,
            DepthWrite = false,
            DepthFunc = DepthFunc.Always,
            Blending = Blending.MultiplyBlending,
            ColorWrite = false,
            VertexColors = true,
            Visible = false,
            ToneMapped = false,
            PremultipliedAlpha = true,
            PolygonOffset = true,
            PolygonOffsetFactor = 2,
            PolygonOffsetUnits = 3,
            Dithering = true,
            AlphaToCoverage = true,
            ForceSinglePass = true,
            UserData = userData,
            Wireframe = true,
            WireframeLinewidth = 2,
            WireframeLinecap = "butt",
            WireframeLinejoin = "miter",
            Fog = false,
            Reflectivity = 0.5f,
            RefractionRatio = 0.5f,
        };
        source.Color = 0x00ff00;

        MeshBasicMaterial clone = source.Clone();
        Assert.NotSame(source, clone);
        Assert.NotEqual(source.Id, clone.Id);
        Assert.Equal("red", clone.Name);
        Assert.Equal(Side.Back, clone.Side);
        Assert.True(clone.Transparent);
        Assert.Equal(0.25f, clone.Opacity);
        Assert.Equal(0.1f, clone.AlphaTest);
        Assert.False(clone.DepthTest);
        Assert.False(clone.DepthWrite);
        Assert.Equal(DepthFunc.Always, clone.DepthFunc);
        Assert.Equal(Blending.MultiplyBlending, clone.Blending);
        Assert.False(clone.ColorWrite);
        Assert.True(clone.VertexColors);
        Assert.False(clone.Visible);
        Assert.False(clone.ToneMapped);
        Assert.True(clone.PremultipliedAlpha);
        Assert.True(clone.PolygonOffset);
        Assert.Equal(2, clone.PolygonOffsetFactor);
        Assert.Equal(3, clone.PolygonOffsetUnits);
        Assert.True(clone.Dithering);
        Assert.True(clone.AlphaToCoverage);
        Assert.True(clone.ForceSinglePass);
        Assert.Same(userData, clone.UserData);
        Assert.Equal(new Color(0x00ff00), clone.Color);
        Assert.True(clone.Wireframe);
        Assert.Equal(2, clone.WireframeLinewidth);
        Assert.Equal("butt", clone.WireframeLinecap);
        Assert.Equal("miter", clone.WireframeLinejoin);
        Assert.False(clone.Fog);
        Assert.Equal(0.5f, clone.Reflectivity);
        Assert.Equal(0.5f, clone.RefractionRatio);

        // the copy owns its color
        clone.Color.SetHex(0x0000ff);
        Assert.Equal(new Color(0x00ff00), source.Color);
    }

    [Fact]
    public void CopyAndCloneNormalDepthAndBase()
    {
        var normal = new MeshNormalMaterial { FlatShading = true, Wireframe = true, WireframeLinewidth = 3 };
        MeshNormalMaterial normalClone = normal.Clone();
        Assert.True(normalClone.FlatShading);
        Assert.True(normalClone.Wireframe);
        Assert.Equal(3, normalClone.WireframeLinewidth);

        var depth = new MeshDepthMaterial { DepthPacking = DepthPacking.RGBA, Wireframe = true, WireframeLinewidth = 4 };
        MeshDepthMaterial depthClone = depth.Clone();
        Assert.Equal(DepthPacking.RGBA, depthClone.DepthPacking);
        Assert.True(depthClone.Wireframe);
        Assert.Equal(4, depthClone.WireframeLinewidth);

        var baseMaterial = new Material { Side = Side.Double, Name = "b" };
        Material baseClone = baseMaterial.Clone();
        Assert.IsType<Material>(baseClone);
        Assert.Equal(Side.Double, baseClone.Side);
        Assert.Equal("b", baseClone.Name);

        // copying across types copies the shared base properties only
        var basic = new MeshBasicMaterial();
        basic.Copy(normal);
        Assert.False(basic.Wireframe);
    }

    [Fact]
    public void DisposeSetsIsDisposed()
    {
        var m = new MeshNormalMaterial();
        m.Dispose();
        Assert.True(m.IsDisposed);
    }
}
