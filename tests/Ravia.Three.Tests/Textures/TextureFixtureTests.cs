using System.Reflection;
using System.Text.Json;
using Ravia.Three.Tests.Fixtures;
using Xunit;

namespace Ravia.Three.Tests.Textures;

/// <summary>
/// Must-fail #1, fixtures half (plan m10b F2b): <see cref="Texture"/>/<see cref="DataTexture"/> defaults,
/// <c>updateMatrix</c>, <c>transformUv</c>, <c>copy</c>/<c>clone</c>, <c>needsUpdate</c> and the material map
/// properties equal three.js r186 (<c>Fixtures/three-r186/textures.json</c>) within 1e-6.
/// </summary>
public sealed class TextureFixtureTests
{
    private const double Tolerance = 1e-6;

    private static JsonElement Root => FixtureLoader.Load("textures");

    private static void Near(double expected, double actual, string what) =>
        Assert.True(
            System.Math.Abs(expected - actual) <= Tolerance * System.Math.Max(1, System.Math.Abs(expected)),
            $"{what}: expected {expected}, got {actual}");

    private static void AssertState(JsonElement e, Texture t, string what)
    {
        Assert.Equal(e.GetProperty("mapping").GetInt32(), t.Mapping);
        Assert.Equal(e.GetProperty("channel").GetInt32(), t.Channel);
        Assert.Equal(e.GetProperty("wrapS").GetInt32(), t.WrapS);
        Assert.Equal(e.GetProperty("wrapT").GetInt32(), t.WrapT);
        Assert.Equal(e.GetProperty("magFilter").GetInt32(), t.MagFilter);
        Assert.Equal(e.GetProperty("minFilter").GetInt32(), t.MinFilter);
        Assert.Equal(e.GetProperty("anisotropy").GetInt32(), t.Anisotropy);
        Assert.Equal(e.GetProperty("format").GetInt32(), t.Format);
        Assert.Null(t.InternalFormat);
        Assert.Equal(JsonValueKind.Null, e.GetProperty("internalFormat").ValueKind);
        Assert.Equal(e.GetProperty("type").GetInt32(), t.Type);
        Near(e.GetProperty("offset")[0].GetDouble(), t.Offset.X, what + " offset.x");
        Near(e.GetProperty("offset")[1].GetDouble(), t.Offset.Y, what + " offset.y");
        Near(e.GetProperty("repeat")[0].GetDouble(), t.Repeat.X, what + " repeat.x");
        Near(e.GetProperty("repeat")[1].GetDouble(), t.Repeat.Y, what + " repeat.y");
        Near(e.GetProperty("center")[0].GetDouble(), t.Center.X, what + " center.x");
        Near(e.GetProperty("center")[1].GetDouble(), t.Center.Y, what + " center.y");
        Near(e.GetProperty("rotation").GetDouble(), t.Rotation, what + " rotation");
        Assert.Equal(e.GetProperty("matrixAutoUpdate").GetBoolean(), t.MatrixAutoUpdate);
        AssertMatrix(e.GetProperty("matrix"), t.Matrix, what);
        Assert.Equal(e.GetProperty("generateMipmaps").GetBoolean(), t.GenerateMipmaps);
        Assert.Equal(e.GetProperty("premultiplyAlpha").GetBoolean(), t.PremultiplyAlpha);
        Assert.Equal(e.GetProperty("flipY").GetBoolean(), t.FlipY);
        Assert.Equal(e.GetProperty("unpackAlignment").GetInt32(), t.UnpackAlignment);
        Assert.Equal(e.GetProperty("colorSpace").GetInt32(), (int)t.ColorSpace);
        Assert.Equal(e.GetProperty("version").GetInt32(), t.Version);
        Assert.Equal(e.GetProperty("sourceVersion").GetInt32(), t.Source.Version);
        Assert.Equal(e.GetProperty("width").GetInt32(), t.Width);
        Assert.Equal(e.GetProperty("height").GetInt32(), t.Height);
        Assert.Equal(e.GetProperty("mipmaps").GetInt32(), t.Mipmaps.Count);
        Assert.Equal(e.GetProperty("name").GetString(), t.Name);
    }

    private static void AssertMatrix(JsonElement e, Matrix3 m, string what)
    {
        for (int i = 0; i < 9; i++)
        {
            Near(e[i].GetDouble(), m.Elements[i], $"{what} matrix[{i}]");
        }
    }

    private static void ApplyTransform(Texture t, JsonElement c)
    {
        t.Offset.Set(FixtureLoader.F(c.GetProperty("offset")[0]), FixtureLoader.F(c.GetProperty("offset")[1]));
        t.Repeat.Set(FixtureLoader.F(c.GetProperty("repeat")[0]), FixtureLoader.F(c.GetProperty("repeat")[1]));
        t.Rotation = FixtureLoader.F(c.GetProperty("rotation"));
        t.Center.Set(FixtureLoader.F(c.GetProperty("center")[0]), FixtureLoader.F(c.GetProperty("center")[1]));
    }

    private static readonly Dictionary<string, int> Constants = new(StringComparer.Ordinal)
    {
        ["UVMapping"] = ThreeConstants.UVMapping,
        ["RepeatWrapping"] = ThreeConstants.RepeatWrapping,
        ["ClampToEdgeWrapping"] = ThreeConstants.ClampToEdgeWrapping,
        ["MirroredRepeatWrapping"] = ThreeConstants.MirroredRepeatWrapping,
        ["NearestFilter"] = ThreeConstants.NearestFilter,
        ["NearestMipmapNearestFilter"] = ThreeConstants.NearestMipmapNearestFilter,
        ["NearestMipmapLinearFilter"] = ThreeConstants.NearestMipmapLinearFilter,
        ["LinearFilter"] = ThreeConstants.LinearFilter,
        ["LinearMipmapNearestFilter"] = ThreeConstants.LinearMipmapNearestFilter,
        ["LinearMipmapLinearFilter"] = ThreeConstants.LinearMipmapLinearFilter,
        ["UnsignedByteType"] = ThreeConstants.UnsignedByteType,
        ["FloatType"] = ThreeConstants.FloatType,
        ["HalfFloatType"] = ThreeConstants.HalfFloatType,
        ["RGBAFormat"] = ThreeConstants.RGBAFormat,
        ["RedFormat"] = ThreeConstants.RedFormat,
        ["RGFormat"] = ThreeConstants.RGFormat,
        ["TangentSpaceNormalMap"] = (int)ThreeConstants.TangentSpaceNormalMap,
        ["ObjectSpaceNormalMap"] = (int)ThreeConstants.ObjectSpaceNormalMap,
    };

    [Fact]
    public void Constants_MatchR186()
    {
        JsonElement c = Root.GetProperty("defaults").GetProperty("constants");
        foreach (JsonProperty p in c.EnumerateObject())
        {
            Assert.True(Constants.TryGetValue(p.Name, out int value), p.Name);
            Assert.Equal(p.Value.GetInt32(), value);
        }

        Assert.Equal(Constants.Count, c.EnumerateObject().Count());
    }

    [Fact]
    public void Texture_Defaults_MatchR186() =>
        AssertState(Root.GetProperty("defaults").GetProperty("Texture"), new Texture(), "Texture");

    [Fact]
    public void DataTexture_Defaults_MatchR186()
    {
        JsonElement d = Root.GetProperty("defaults");
        AssertState(d.GetProperty("DataTexture"), new DataTexture(new byte[4 * 3 * 2], 3, 2), "DataTexture");
        AssertState(d.GetProperty("DataTextureRed"), new DataTexture(new byte[3], 3, 1, ThreeConstants.RedFormat), "DataTextureRed");
        AssertState(d.GetProperty("DataTextureNoData"), new DataTexture(), "DataTextureNoData");
    }

    [Fact]
    public void UpdateMatrix_MatchesR186()
    {
        foreach (JsonElement c in Root.GetProperty("matrices").EnumerateArray())
        {
            var t = new Texture();
            ApplyTransform(t, c);
            t.UpdateMatrix();
            AssertMatrix(c.GetProperty("matrix"), t.Matrix, c.ToString());
        }
    }

    [Fact]
    public void TransformUv_EveryWrapModeAndFlipY_MatchesR186()
    {
        JsonElement root = Root;
        int cases = 0;
        foreach (JsonElement c in root.GetProperty("transformUv").EnumerateArray())
        {
            var t = new Texture(null, c.GetProperty("mapping").GetInt32())
            {
                WrapS = c.GetProperty("wrapS").GetInt32(),
                WrapT = c.GetProperty("wrapT").GetInt32(),
                FlipY = c.GetProperty("flipY").GetBoolean(),
            };
            ApplyTransform(t, c);
            t.UpdateMatrix();
            JsonElement outputs = c.GetProperty("uvs");
            JsonElement inputs = root.GetProperty("uvInputs");
            for (int i = 0; i < outputs.GetArrayLength(); i++)
            {
                var uv = new Vector2(FixtureLoader.F(inputs[i][0]), FixtureLoader.F(inputs[i][1]));
                ref Vector2 result = ref t.TransformUv(ref uv);
                Assert.Equal(uv, result);
                Near(outputs[i][0].GetDouble(), uv.X, $"{c.GetProperty("wrapS")}/{c.GetProperty("flipY")} uv[{i}].x");
                Near(outputs[i][1].GetDouble(), uv.Y, $"{c.GetProperty("wrapS")}/{c.GetProperty("flipY")} uv[{i}].y");
                cases++;
            }
        }

        Assert.True(cases >= 3 * 2 * 3 * 12, $"only {cases} transformUv cases");
    }

    [Fact]
    public void CopyAndClone_ShareSourceAndBumpVersions_AsR186()
    {
        JsonElement c = Root.GetProperty("copy");
        var src = new Texture
        {
            Name = "src",
            Channel = 1,
            WrapS = ThreeConstants.RepeatWrapping,
            WrapT = ThreeConstants.MirroredRepeatWrapping,
            MagFilter = ThreeConstants.NearestFilter,
            MinFilter = ThreeConstants.LinearFilter,
            Anisotropy = 8,
            Format = ThreeConstants.RedFormat,
            Type = ThreeConstants.HalfFloatType,
            Rotation = 0.5f,
            MatrixAutoUpdate = false,
            GenerateMipmaps = false,
            PremultiplyAlpha = true,
            FlipY = false,
            UnpackAlignment = 2,
            ColorSpace = ThreeConstants.SRGBColorSpace,
        };
        src.Offset.Set(0.25f, 0.5f);
        src.Repeat.Set(2, 3);
        src.Center.Set(0.5f, 0.5f);
        src.UpdateMatrix();
        src.NeedsUpdate = true;
        src.NeedsUpdate = true;
        AssertState(c.GetProperty("source"), src, "source");

        Texture clone = src.Clone();
        var copied = new Texture { NeedsUpdate = true };
        copied.Copy(src);
        AssertState(c.GetProperty("clone"), clone, "clone");
        AssertState(c.GetProperty("copied"), copied, "copied");
        AssertState(c.GetProperty("sourceAfter"), src, "sourceAfter");
        Assert.Equal(c.GetProperty("cloneSharesSource").GetBoolean(), ReferenceEquals(clone.Source, src.Source));
        Assert.Equal(c.GetProperty("copySharesSource").GetBoolean(), ReferenceEquals(copied.Source, src.Source));
        Assert.Equal(c.GetProperty("cloneSameId").GetBoolean(), clone.Id == src.Id);
        Assert.Equal(c.GetProperty("cloneSameUuid").GetBoolean(), clone.Uuid == src.Uuid);
    }

    [Fact]
    public void NeedsUpdate_BumpsVersionAndSourceVersion_AsR186()
    {
        JsonElement e = Root.GetProperty("needsUpdate");
        var t = new Texture { NeedsUpdate = true };
        t.NeedsUpdate = false;
        t.NeedsUpdate = true;
        Assert.Equal(e.GetProperty("version").GetInt32(), t.Version);
        Assert.Equal(e.GetProperty("sourceVersion").GetInt32(), t.Source.Version);
    }

    public static TheoryData<string> MaterialTypes()
    {
        var data = new TheoryData<string>();
        foreach (JsonProperty p in FixtureLoader.Load("textures").GetProperty("materialMaps").EnumerateObject())
        {
            data.Add(p.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(MaterialTypes))]
    public void MaterialMaps_DefaultsCopyAndDispose_MatchR186(string type)
    {
        JsonElement e = Root.GetProperty("materialMaps").GetProperty(type);
        Material material = Create(type);
        Type cls = material.GetType();

        // Every r186 map property exists, is a nullable Texture and defaults to null (envMap arrives in F2d).
        var maps = new List<PropertyInfo>();
        foreach (JsonElement name in e.GetProperty("maps").EnumerateArray())
        {
            string js = name.GetString()!;
            if (js == "envMap")
            {
                continue;
            }

            PropertyInfo? p = cls.GetProperty(char.ToUpperInvariant(js[0]) + js[1..]);
            Assert.True(p is not null, $"{type}.{js} missing");
            Assert.Equal(typeof(Texture), p.PropertyType);
            Assert.Null(p.GetValue(material));
            maps.Add(p);
        }

        // No extra map properties beyond r186's.
        int declared = cls.GetProperties().Count(p => p.PropertyType == typeof(Texture));
        Assert.Equal(maps.Count, declared);

        // Scalars.
        foreach (string scalar in new[] { "bumpScale", "displacementScale", "displacementBias", "aoMapIntensity", "lightMapIntensity" })
        {
            PropertyInfo? p = cls.GetProperty(char.ToUpperInvariant(scalar[0]) + scalar[1..]);
            if (e.TryGetProperty(scalar, out JsonElement v))
            {
                Assert.True(p is not null, $"{type}.{scalar} missing");
                Assert.Equal(FixtureLoader.F(v), (float)p.GetValue(material)!);
            }
            else
            {
                Assert.Null(p);
            }
        }

        AssertVector(e, "normalScale", material);
        AssertVector(e, "clearcoatNormalScale", material);
        if (e.TryGetProperty("normalMapType", out JsonElement nmt))
        {
            Assert.Equal(nmt.GetInt32(), (int)(NormalMapType)cls.GetProperty("NormalMapType")!.GetValue(material)!);
        }

        // copy shares textures by reference; dispose never disposes them.
        var tex = new Texture();
        Material a = Create(type);
        foreach (PropertyInfo p in maps)
        {
            p.SetValue(a, tex);
        }

        Material b = Create(type).Copy(a);
        Assert.Equal(e.GetProperty("copySharesTextures").GetBoolean(), maps.All(p => ReferenceEquals(p.GetValue(b), tex)));
        Material cloned = a.Clone();
        Assert.All(maps, p => Assert.Same(tex, p.GetValue(cloned)));
        a.Dispose();
        Assert.Equal(e.GetProperty("disposeDisposesTextures").GetBoolean(), tex.IsDisposed);
    }

    private static void AssertVector(JsonElement e, string name, Material material)
    {
        string prop = char.ToUpperInvariant(name[0]) + name[1..];
        if (!e.TryGetProperty(name, out JsonElement v))
        {
            Assert.Null(material.GetType().GetProperty(prop));
            return;
        }

        // ref-returning properties cannot be read through reflection; read them through the typed API instead.
        Vector2 actual = (material, name) switch
        {
            (MeshPhysicalMaterial p, "clearcoatNormalScale") => p.ClearcoatNormalScale,
            (MeshStandardMaterial s, "normalScale") => s.NormalScale,
            (MeshLambertMaterial l, "normalScale") => l.NormalScale,
            (MeshPhongMaterial p, "normalScale") => p.NormalScale,
            (MeshToonMaterial t, "normalScale") => t.NormalScale,
            (MeshMatcapMaterial m, "normalScale") => m.NormalScale,
            (MeshNormalMaterial n, "normalScale") => n.NormalScale,
            _ => throw new InvalidOperationException($"{material.Type}.{name}"),
        };
        Assert.Equal(new Vector2(FixtureLoader.F(v[0]), FixtureLoader.F(v[1])), actual);
    }

    private static Material Create(string type) => type switch
    {
        "MeshBasicMaterial" => new MeshBasicMaterial(),
        "MeshLambertMaterial" => new MeshLambertMaterial(),
        "MeshPhongMaterial" => new MeshPhongMaterial(),
        "MeshToonMaterial" => new MeshToonMaterial(),
        "MeshMatcapMaterial" => new MeshMatcapMaterial(),
        "MeshStandardMaterial" => new MeshStandardMaterial(),
        "MeshPhysicalMaterial" => new MeshPhysicalMaterial(),
        "MeshDepthMaterial" => new MeshDepthMaterial(),
        "MeshNormalMaterial" => new MeshNormalMaterial(),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type),
    };
}
