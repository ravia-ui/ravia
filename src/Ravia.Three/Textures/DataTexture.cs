// Ported from three.js r186 (src/textures/DataTexture.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10b F2b D7): typed constructors for byte[] / Half[] / float[]. The type defaults from the array
// (three.js keeps UnsignedByteType whatever the TypedArray) and a mismatched array/format/type or length throws
// ArgumentException at construction instead of failing at upload. Not ported: isDataTexture.

namespace Ravia.Three;

/// <summary>
/// A texture built from raw texel data (three.js <c>DataTexture</c>). The array is owned by the application: edit it
/// in place and set <see cref="Texture.NeedsUpdate"/> to re-upload it.
/// </summary>
/// <remarks>
/// Defaults differ from <see cref="Texture"/> as in r186: <see cref="ThreeConstants.NearestFilter"/> for both filters,
/// no mipmaps, no vertical flip, unpack alignment 1. Supported combinations (plan D3), checked by the constructors:
/// RGBA, RG and Red with <see cref="byte"/> data, RGBA and Red with <see cref="Half"/> data, RGBA and Red with
/// <see cref="float"/> data (uploaded as 16-bit float). A later mutation into any other combination renders the
/// default texture and counts one renderer error.
/// </remarks>
public class DataTexture : Texture
{
    /// <summary>Creates a 1 × 1 data texture without data (three.js <c>new DataTexture()</c>).</summary>
    public DataTexture()
        : base(new TextureImage(1, 1), magFilter: ThreeConstants.NearestFilter, minFilter: ThreeConstants.NearestFilter) =>
        InitDataDefaults();

    /// <summary>Creates a texture from 8-bit texels (type defaults to <see cref="ThreeConstants.UnsignedByteType"/>).</summary>
    /// <param name="data">Texel components, <c>width × height × channels(format)</c> long.</param>
    /// <param name="width">Width in texels (≥ 1).</param>
    /// <param name="height">Height in texels (≥ 1).</param>
    /// <param name="format"><see cref="ThreeConstants.RGBAFormat"/> (default), <see cref="ThreeConstants.RGFormat"/> or <see cref="ThreeConstants.RedFormat"/>.</param>
    /// <param name="type">Component type; must be <see cref="ThreeConstants.UnsignedByteType"/> when given.</param>
    /// <param name="mapping">Mapping (<see langword="null"/>: <see cref="Texture.DefaultMapping"/>).</param>
    /// <param name="wrapS">Horizontal wrapping.</param>
    /// <param name="wrapT">Vertical wrapping.</param>
    /// <param name="magFilter">Magnification filter (default <see cref="ThreeConstants.NearestFilter"/>).</param>
    /// <param name="minFilter">Minification filter (default <see cref="ThreeConstants.NearestFilter"/>).</param>
    /// <param name="anisotropy">Anisotropy (<see langword="null"/>: <see cref="Texture.DefaultAnisotropy"/>).</param>
    /// <param name="colorSpace">Colour space of the texels.</param>
    /// <exception cref="ArgumentException">The format, type, size or array length do not match, or the format is not supported for this array type.</exception>
    public DataTexture(
        byte[] data,
        int width,
        int height,
        int format = ThreeConstants.RGBAFormat,
        int? type = null,
        int? mapping = null,
        int wrapS = ThreeConstants.ClampToEdgeWrapping,
        int wrapT = ThreeConstants.ClampToEdgeWrapping,
        int magFilter = ThreeConstants.NearestFilter,
        int minFilter = ThreeConstants.NearestFilter,
        int? anisotropy = null,
        ColorSpace colorSpace = ColorSpace.NoColorSpace)
        : base(
            Validate(data, data?.Length ?? 0, width, height, format, type ?? ThreeConstants.UnsignedByteType, ThreeConstants.UnsignedByteType),
            mapping, wrapS, wrapT, magFilter, minFilter, format, type ?? ThreeConstants.UnsignedByteType, anisotropy, colorSpace) =>
        InitDataDefaults();

    /// <summary>Creates a texture from 16-bit float texels (type defaults to <see cref="ThreeConstants.HalfFloatType"/>).</summary>
    /// <param name="data">Texel components, <c>width × height × channels(format)</c> long.</param>
    /// <param name="width">Width in texels (≥ 1).</param>
    /// <param name="height">Height in texels (≥ 1).</param>
    /// <param name="format"><see cref="ThreeConstants.RGBAFormat"/> (default) or <see cref="ThreeConstants.RedFormat"/>.</param>
    /// <param name="type">Component type; must be <see cref="ThreeConstants.HalfFloatType"/> when given.</param>
    /// <param name="mapping">Mapping (<see langword="null"/>: <see cref="Texture.DefaultMapping"/>).</param>
    /// <param name="wrapS">Horizontal wrapping.</param>
    /// <param name="wrapT">Vertical wrapping.</param>
    /// <param name="magFilter">Magnification filter (default <see cref="ThreeConstants.NearestFilter"/>).</param>
    /// <param name="minFilter">Minification filter (default <see cref="ThreeConstants.NearestFilter"/>).</param>
    /// <param name="anisotropy">Anisotropy (<see langword="null"/>: <see cref="Texture.DefaultAnisotropy"/>).</param>
    /// <param name="colorSpace">Colour space of the texels.</param>
    /// <exception cref="ArgumentException">The format, type, size or array length do not match, or the format is not supported for this array type.</exception>
    public DataTexture(
        Half[] data,
        int width,
        int height,
        int format = ThreeConstants.RGBAFormat,
        int? type = null,
        int? mapping = null,
        int wrapS = ThreeConstants.ClampToEdgeWrapping,
        int wrapT = ThreeConstants.ClampToEdgeWrapping,
        int magFilter = ThreeConstants.NearestFilter,
        int minFilter = ThreeConstants.NearestFilter,
        int? anisotropy = null,
        ColorSpace colorSpace = ColorSpace.NoColorSpace)
        : base(
            Validate(data, data?.Length ?? 0, width, height, format, type ?? ThreeConstants.HalfFloatType, ThreeConstants.HalfFloatType),
            mapping, wrapS, wrapT, magFilter, minFilter, format, type ?? ThreeConstants.HalfFloatType, anisotropy, colorSpace) =>
        InitDataDefaults();

    /// <summary>Creates a texture from 32-bit float texels (type defaults to <see cref="ThreeConstants.FloatType"/>; uploaded as 16-bit float).</summary>
    /// <param name="data">Texel components, <c>width × height × channels(format)</c> long.</param>
    /// <param name="width">Width in texels (≥ 1).</param>
    /// <param name="height">Height in texels (≥ 1).</param>
    /// <param name="format"><see cref="ThreeConstants.RGBAFormat"/> (default) or <see cref="ThreeConstants.RedFormat"/>.</param>
    /// <param name="type">Component type; must be <see cref="ThreeConstants.FloatType"/> when given.</param>
    /// <param name="mapping">Mapping (<see langword="null"/>: <see cref="Texture.DefaultMapping"/>).</param>
    /// <param name="wrapS">Horizontal wrapping.</param>
    /// <param name="wrapT">Vertical wrapping.</param>
    /// <param name="magFilter">Magnification filter (default <see cref="ThreeConstants.NearestFilter"/>).</param>
    /// <param name="minFilter">Minification filter (default <see cref="ThreeConstants.NearestFilter"/>).</param>
    /// <param name="anisotropy">Anisotropy (<see langword="null"/>: <see cref="Texture.DefaultAnisotropy"/>).</param>
    /// <param name="colorSpace">Colour space of the texels.</param>
    /// <exception cref="ArgumentException">The format, type, size or array length do not match, or the format is not supported for this array type.</exception>
    public DataTexture(
        float[] data,
        int width,
        int height,
        int format = ThreeConstants.RGBAFormat,
        int? type = null,
        int? mapping = null,
        int wrapS = ThreeConstants.ClampToEdgeWrapping,
        int wrapT = ThreeConstants.ClampToEdgeWrapping,
        int magFilter = ThreeConstants.NearestFilter,
        int minFilter = ThreeConstants.NearestFilter,
        int? anisotropy = null,
        ColorSpace colorSpace = ColorSpace.NoColorSpace)
        : base(
            Validate(data, data?.Length ?? 0, width, height, format, type ?? ThreeConstants.FloatType, ThreeConstants.FloatType),
            mapping, wrapS, wrapT, magFilter, minFilter, format, type ?? ThreeConstants.FloatType, anisotropy, colorSpace) =>
        InitDataDefaults();

    /// <summary>Number of components per texel of <paramref name="format"/> (RGBA 4, RG 2, Red 1), or 0 when unsupported.</summary>
    internal static int ChannelsOf(int format) => format switch
    {
        ThreeConstants.RGBAFormat => 4,
        ThreeConstants.RGFormat => 2,
        ThreeConstants.RedFormat => 1,
        _ => 0,
    };

    /// <inheritdoc />
    public override DataTexture Clone() => (DataTexture)new DataTexture().Copy(this);

    private static TextureImage Validate(Array? data, int length, int width, int height, int format, int type, int arrayType)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (width < 1 || height < 1)
        {
            throw new ArgumentException($"DataTexture size must be at least 1 × 1 (got {width} × {height}).", nameof(width));
        }

        if (type != arrayType)
        {
            throw new ArgumentException(
                $"DataTexture type {type} does not match the {data.GetType().Name} data (expected {arrayType}).", nameof(type));
        }

        int channels = ChannelsOf(format);
        if (channels == 0)
        {
            throw new ArgumentException(
                $"DataTexture format {format} is not supported (use RGBAFormat, RGFormat or RedFormat).", nameof(format));
        }

        if (format == ThreeConstants.RGFormat && arrayType != ThreeConstants.UnsignedByteType)
        {
            // Plan D3: RG is 8-bit only (no RG16F upload path).
            throw new ArgumentException(
                $"DataTexture RGFormat needs byte[] data (got {data.GetType().Name}); use RGBAFormat or RedFormat.", nameof(format));
        }

        long expected = (long)width * height * channels;
        if (length != expected)
        {
            throw new ArgumentException(
                $"DataTexture data has {length} components; {width} × {height} × {channels} = {expected} expected.", nameof(data));
        }

        return new TextureImage(width, height, data);
    }

    private void InitDataDefaults()
    {
        GenerateMipmaps = false;
        FlipY = false;
        UnpackAlignment = 1;
    }
}
