using Xunit;

namespace Ravia.Three.Tests.Textures;

/// <summary>Behaviour of <see cref="Texture"/> and <see cref="TextureSource"/> beyond the r186 fixtures (plan m10b F2b D7).</summary>
public sealed class TextureTests
{
    [Fact]
    public void Ids_AreUniqueAndIncreasing()
    {
        var a = new Texture();
        var b = new Texture();
        Assert.True(b.Id > a.Id);
        Assert.True(b.Source.Id > a.Source.Id);
    }

    [Fact]
    public void Uuid_IsLazyAndSettable()
    {
        var t = new Texture();
        string uuid = t.Uuid;
        Assert.Equal(36, uuid.Length);
        Assert.Equal(uuid, t.Uuid);
        t.Uuid = "custom";
        Assert.Equal("custom", t.Uuid);

        var s = new TextureSource();
        Assert.Equal(36, s.Uuid.Length);
        s.Uuid = "src";
        Assert.Equal("src", s.Uuid);
    }

    [Fact]
    public void Image_ReadsAndWritesTheSharedSource()
    {
        var t = new Texture();
        Assert.Null(t.Image);
        Assert.Equal(0, t.Width);
        Assert.Equal(0, t.Height);
        Assert.Equal(default, t.Source.GetSize());

        var image = new TextureImage(64, 32);
        t.Image = image;
        Assert.Same(image, t.Source.Data);
        Assert.Equal(64, t.Width);
        Assert.Equal(32, t.Height);
        Assert.Equal(new Vector3(64, 32, 0), t.Source.GetSize());
        Assert.Equal(64, image.NaturalWidth);
        Assert.Equal(32, image.NaturalHeight);

        // A clone shares the source, so an image swap is seen by both (three.js shares TextureSource).
        Texture clone = t.Clone();
        var other = new TextureImage(8, 8);
        clone.Image = other;
        Assert.Same(other, t.Image);
    }

    [Fact]
    public void Constructor_PassesEveryParameter()
    {
        var image = new TextureImage(4, 4);
        var t = new Texture(
            image,
            ThreeConstants.EquirectangularReflectionMapping,
            ThreeConstants.RepeatWrapping,
            ThreeConstants.MirroredRepeatWrapping,
            ThreeConstants.NearestFilter,
            ThreeConstants.LinearFilter,
            ThreeConstants.RGFormat,
            ThreeConstants.HalfFloatType,
            4,
            ColorSpace.SRGB);
        Assert.Same(image, t.Image);
        Assert.Equal(ThreeConstants.EquirectangularReflectionMapping, t.Mapping);
        Assert.Equal(ThreeConstants.RepeatWrapping, t.WrapS);
        Assert.Equal(ThreeConstants.MirroredRepeatWrapping, t.WrapT);
        Assert.Equal(ThreeConstants.NearestFilter, t.MagFilter);
        Assert.Equal(ThreeConstants.LinearFilter, t.MinFilter);
        Assert.Equal(ThreeConstants.RGFormat, t.Format);
        Assert.Equal(ThreeConstants.HalfFloatType, t.Type);
        Assert.Equal(4, t.Anisotropy);
        Assert.Equal(ColorSpace.SRGB, t.ColorSpace);
    }

    [Fact]
    public void DefaultMappingAndAnisotropy_AreProcessWideDefaults()
    {
        int mapping = Texture.DefaultMapping, anisotropy = Texture.DefaultAnisotropy;
        try
        {
            Texture.DefaultMapping = ThreeConstants.CubeUVReflectionMapping;
            Texture.DefaultAnisotropy = 8;
            var t = new Texture();
            Assert.Equal(ThreeConstants.CubeUVReflectionMapping, t.Mapping);
            Assert.Equal(8, t.Anisotropy);
        }
        finally
        {
            Texture.DefaultMapping = mapping;
            Texture.DefaultAnisotropy = anisotropy;
        }
    }

    [Fact]
    public void PropertyChanges_DoNotBumpVersion_LikeR186()
    {
        var t = new Texture
        {
            WrapS = ThreeConstants.RepeatWrapping,
            MinFilter = ThreeConstants.NearestFilter,
            ColorSpace = ColorSpace.SRGB,
            FlipY = false,
            Rotation = 1,
        };
        t.Offset.Set(0.5f, 0.5f);
        Assert.Equal(0, t.Version);
        t.NeedsUpdate = false;
        Assert.Equal(0, t.Version);
        t.NeedsUpdate = true;
        Assert.Equal(1, t.Version);
        Assert.Equal(1, t.Source.Version);

        var source = new TextureSource { NeedsUpdate = true };
        source.NeedsUpdate = false;
        Assert.Equal(1, source.Version);
    }

    [Fact]
    public void MatrixAutoUpdateFalse_KeepsTheUserMatrix()
    {
        var t = new Texture { MatrixAutoUpdate = false };
        t.Matrix.Set(2, 0, 0.5f, 0, 3, 0.25f, 0, 0, 1);
        Matrix3 user = t.Matrix;
        t.Offset.Set(9, 9);
        Assert.Equal(user, t.Matrix);
        Texture clone = t.Clone();
        Assert.False(clone.MatrixAutoUpdate);
        Assert.Equal(user, clone.Matrix);

        // UpdateMatrix still recomputes on demand (three.js updateMatrix ignores matrixAutoUpdate).
        t.UpdateMatrix();
        Assert.Equal(9, t.Matrix.Elements[6], 6);
        Assert.Equal(9, t.Matrix.Elements[7], 6);
    }

    [Fact]
    public void TransformUv_UnknownWrapMode_LeavesTheCoordinate()
    {
        var t = new Texture { WrapS = 4242, WrapT = 4242, FlipY = false };
        var uv = new Vector2(1.5f, -0.25f);
        t.TransformUv(ref uv);
        Assert.Equal(new Vector2(1.5f, -0.25f), uv);
    }

    [Fact]
    public void Copy_CopiesMipmapsByValueAndUserDataByReference()
    {
        var src = new Texture { InternalFormat = "rgba8unorm", UserData = new object() };
        src.Mipmaps.Add(new TextureImage(2, 2));
        var dst = new Texture().Copy(src);
        Assert.Equal("rgba8unorm", dst.InternalFormat);
        Assert.Same(src.UserData, dst.UserData);
        Assert.NotSame(src.Mipmaps, dst.Mipmaps);
        Assert.Same(src.Mipmaps[0], Assert.Single(dst.Mipmaps));
        Assert.Throws<ArgumentNullException>(() => new Texture().Copy(null!));
    }

    [Fact]
    public void Dispose_MarksDisposedAndKeepsTheSource()
    {
        var image = new TextureImage(2, 2);
        var t = new Texture(image);
        TextureSource source = t.Source;
        Assert.False(t.IsDisposed);
        t.Dispose();
        Assert.True(t.IsDisposed);
        Assert.Same(source, t.Source);
        Assert.Same(image, t.Image);
        Assert.Null(t.RendererSlots);
        t.Dispose();
        Assert.True(t.IsDisposed);
    }

    [Fact]
    public void Source_LoadState_DependsOnData()
    {
        Assert.Equal(TextureLoadState.Unloaded, new TextureSource().LoadState);
        Assert.Equal(TextureLoadState.Ready, new TextureSource(new TextureImage(1, 1)).LoadState);
        Assert.Equal(TextureLoadState.Ready, new DataTexture().Source.LoadState);
        var s = new TextureSource();
        Assert.True(s.DataReady);
        Assert.Null(s.Origin);
        Assert.Null(s.DecodedImage);
        Assert.Null(s.LoadError);
        s.LoadState = TextureLoadState.Reloading;
        s.DataReady = false;
        Assert.Equal(TextureLoadState.Reloading, s.LoadState);
        Assert.False(s.DataReady);
    }
}
