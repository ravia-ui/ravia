using Xunit;

namespace Ravia.Three.Tests.Textures;

/// <summary><see cref="DataTexture"/> constructors, validation and defaults (plan m10b F2b D7, must-fail #1).</summary>
public sealed class DataTextureTests
{
    [Fact]
    public void ByteData_DefaultsToUnsignedByteAndR186DataDefaults()
    {
        byte[] data = [80, 160, 255];
        var t = new DataTexture(data, 3, 1, ThreeConstants.RedFormat);
        Assert.Same(data, t.Image!.Data);
        Assert.Equal(3, t.Width);
        Assert.Equal(1, t.Height);
        Assert.Equal(ThreeConstants.RedFormat, t.Format);
        Assert.Equal(ThreeConstants.UnsignedByteType, t.Type);
        Assert.Equal(ThreeConstants.NearestFilter, t.MagFilter);
        Assert.Equal(ThreeConstants.NearestFilter, t.MinFilter);
        Assert.False(t.GenerateMipmaps);
        Assert.False(t.FlipY);
        Assert.Equal(1, t.UnpackAlignment);
        Assert.Equal(0, t.Version);
    }

    [Fact]
    public void HalfAndFloatData_DefaultTheTypeFromTheArray()
    {
        var half = new DataTexture(new Half[4 * 2 * 2], 2, 2);
        Assert.Equal(ThreeConstants.HalfFloatType, half.Type);
        Assert.Equal(ThreeConstants.RGBAFormat, half.Format);

        var single = new DataTexture(new float[3], 3, 1, ThreeConstants.RedFormat, ThreeConstants.FloatType);
        Assert.Equal(ThreeConstants.FloatType, single.Type);
        Assert.Equal(ThreeConstants.RedFormat, single.Format);
        Assert.IsType<float[]>(single.Image!.Data);
    }

    [Fact]
    public void Constructor_PassesSamplerParameters()
    {
        var t = new DataTexture(
            new byte[4],
            1,
            1,
            ThreeConstants.RGBAFormat,
            null,
            ThreeConstants.UVMapping,
            ThreeConstants.RepeatWrapping,
            ThreeConstants.MirroredRepeatWrapping,
            ThreeConstants.LinearFilter,
            ThreeConstants.LinearMipmapLinearFilter,
            2,
            ColorSpace.SRGB);
        Assert.Equal(ThreeConstants.RepeatWrapping, t.WrapS);
        Assert.Equal(ThreeConstants.MirroredRepeatWrapping, t.WrapT);
        Assert.Equal(ThreeConstants.LinearFilter, t.MagFilter);
        Assert.Equal(ThreeConstants.LinearMipmapLinearFilter, t.MinFilter);
        Assert.Equal(2, t.Anisotropy);
        Assert.Equal(ColorSpace.SRGB, t.ColorSpace);

        var h = new DataTexture(new Half[1], 1, 1, ThreeConstants.RedFormat, ThreeConstants.HalfFloatType, null, ThreeConstants.RepeatWrapping);
        Assert.Equal(ThreeConstants.RepeatWrapping, h.WrapS);
        var f = new DataTexture(new float[1], 1, 1, ThreeConstants.RedFormat, null, null, ThreeConstants.RepeatWrapping);
        Assert.Equal(ThreeConstants.RepeatWrapping, f.WrapS);
    }

    [Fact]
    public void LengthMismatch_Throws()
    {
        ArgumentException e = Assert.Throws<ArgumentException>(() => new DataTexture(new byte[11], 3, 1));
        Assert.Equal("data", e.ParamName);
        Assert.Throws<ArgumentException>(() => new DataTexture(new Half[3], 2, 1, ThreeConstants.RedFormat));
        Assert.Throws<ArgumentException>(() => new DataTexture(new float[5], 1, 1));
    }

    [Fact]
    public void TypeMismatch_Throws()
    {
        Assert.Equal("type", Assert.Throws<ArgumentException>(() => new DataTexture(new byte[4], 1, 1, ThreeConstants.RGBAFormat, ThreeConstants.FloatType)).ParamName);
        Assert.Throws<ArgumentException>(() => new DataTexture(new Half[4], 1, 1, ThreeConstants.RGBAFormat, ThreeConstants.UnsignedByteType));
        Assert.Throws<ArgumentException>(() => new DataTexture(new float[4], 1, 1, ThreeConstants.RGBAFormat, ThreeConstants.HalfFloatType));
    }

    [Fact]
    public void UnsupportedFormatOrSize_Throws()
    {
        // Plan D3: RG is 8-bit only; Half[]/float[] RG data never reaches the uploader.
        Assert.Equal("format", Assert.Throws<ArgumentException>(() => new DataTexture(new Half[4], 2, 1, ThreeConstants.RGFormat)).ParamName);
        Assert.Equal("format", Assert.Throws<ArgumentException>(() => new DataTexture(new float[4], 2, 1, ThreeConstants.RGFormat)).ParamName);
        Assert.Equal(ThreeConstants.RedFormat, new DataTexture(new Half[2], 2, 1, ThreeConstants.RedFormat).Format);
        Assert.Equal("format", Assert.Throws<ArgumentException>(() => new DataTexture(new byte[3], 1, 1, ThreeConstants.RGBFormat)).ParamName);
        Assert.Throws<ArgumentException>(() => new DataTexture(new byte[0], 0, 1));
        Assert.Throws<ArgumentException>(() => new DataTexture(new byte[0], 1, 0));
        Assert.Throws<ArgumentNullException>(() => new DataTexture((byte[])null!, 1, 1));
    }

    [Theory]
    [InlineData(ThreeConstants.RGBAFormat, 4)]
    [InlineData(ThreeConstants.RGFormat, 2)]
    [InlineData(ThreeConstants.RedFormat, 1)]
    [InlineData(ThreeConstants.AlphaFormat, 0)]
    public void ChannelsOf_Format(int format, int channels) => Assert.Equal(channels, DataTexture.ChannelsOf(format));

    [Fact]
    public void Clone_IsADataTextureSharingTheArray()
    {
        byte[] data = [1, 2, 3, 4];
        var t = new DataTexture(data, 1, 1) { Name = "d" };
        DataTexture clone = t.Clone();
        Assert.Same(t.Source, clone.Source);
        Assert.Same(data, clone.Image!.Data);
        Assert.False(clone.FlipY);
        Assert.False(clone.GenerateMipmaps);
        Assert.Equal(ThreeConstants.NearestFilter, clone.MagFilter);
        Assert.Equal("d", clone.Name);
        Assert.Equal(1, clone.Version);
    }

    [Fact]
    public void EditInPlace_ThenNeedsUpdate_BumpsVersion()
    {
        byte[] data = [0, 0, 0];
        var t = new DataTexture(data, 3, 1, ThreeConstants.RedFormat);
        data[1] = 255;
        t.NeedsUpdate = true;
        Assert.Equal(1, t.Version);
        Assert.Equal(1, t.Source.Version);
        Assert.Equal((byte)255, ((byte[])t.Image!.Data!)[1]);
    }
}
