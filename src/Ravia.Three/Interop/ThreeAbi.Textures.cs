using System.Runtime.InteropServices;

namespace Ravia.Three.Interop;

/// <summary>Texture and material-maps constants of ABI v3 (plan m10b F2b §6.2–§6.3), mirroring <c>abi.rs</c>.</summary>
internal static partial class ThreeAbi
{
    /// <summary>Texture format: RGBA, <c>u8</c> × 4.</summary>
    internal const uint TexRgba8 = 0;

    /// <summary>Texture format: red, <c>u8</c>.</summary>
    internal const uint TexR8 = 1;

    /// <summary>Texture format: red-green, <c>u8</c> × 2.</summary>
    internal const uint TexRg8 = 2;

    /// <summary>Texture format: RGBA, IEEE half × 4.</summary>
    internal const uint TexRgba16F = 3;

    /// <summary>Texture format: RGBA, <c>f32</c> × 4 (converted to RGBA16F at upload).</summary>
    internal const uint TexRgba32F = 4;

    /// <summary>Texture format: red, <c>f32</c> (converted to R16F at upload).</summary>
    internal const uint TexR32F = 5;

    /// <summary>Texture format: red, IEEE half.</summary>
    internal const uint TexR16F = 6;

    /// <summary>Texture format: precompressed ASTC 4×4 chain (16 B per block; plan F3a-3 K5).</summary>
    internal const uint TexAstc4x4 = 7;

    /// <summary>Texture format: precompressed BC7 chain (16 B per 4×4 block).</summary>
    internal const uint TexBc7 = 8;

    /// <summary>Texture format: precompressed ETC2 RGBA8 chain (16 B per 4×4 block).</summary>
    internal const uint TexEtc2Rgba8 = 9;

    /// <summary>Texture format: explicit RGBA8 level chain (no generation).</summary>
    internal const uint TexRgba8Chain = 10;

    /// <summary>Texture colour space: <c>NoColorSpace</c> / <c>LinearSRGBColorSpace</c> (unorm format).</summary>
    internal const uint TexColorSpaceLinear = 0;

    /// <summary>Texture colour space: <c>SRGBColorSpace</c> (RGBA8 only).</summary>
    internal const uint TexColorSpaceSrgb = 1;

    /// <summary>Texture flag: <c>texture.flipY</c>.</summary>
    internal const uint TexfFlipY = 1u << 0;

    /// <summary>Texture flag: <c>texture.generateMipmaps</c>.</summary>
    internal const uint TexfGenerateMipmaps = 1u << 1;

    /// <summary>Texture flag: <c>texture.premultiplyAlpha</c> (applied to RGBA8 only).</summary>
    internal const uint TexfPremultiplyAlpha = 1u << 2;

    /// <summary>Texture flag: share the resident chain of slot <c>Data</c> (formats 7–10, <c>ByteLen</c> 0).</summary>
    internal const uint TexfShare = 1u << 3;

    /// <summary>Largest anisotropy the native sampler accepts (r186 <c>getMaxAnisotropy</c> answer).</summary>
    internal const int MaxAnisotropy = 16;

    /// <summary>Map index: <c>map</c>.</summary>
    internal const int MapMap = 0;

    /// <summary>Map index: <c>alphaMap</c>.</summary>
    internal const int MapAlpha = 1;

    /// <summary>Map index: <c>aoMap</c>.</summary>
    internal const int MapAo = 2;

    /// <summary>Map index: <c>lightMap</c>.</summary>
    internal const int MapLight = 3;

    /// <summary>Map index: <c>emissiveMap</c>.</summary>
    internal const int MapEmissive = 4;

    /// <summary>Map index: <c>normalMap</c>.</summary>
    internal const int MapNormal = 5;

    /// <summary>Map index: <c>bumpMap</c>.</summary>
    internal const int MapBump = 6;

    /// <summary>Map index: <c>displacementMap</c> (vertex stage).</summary>
    internal const int MapDisplacement = 7;

    /// <summary>Map index: <c>roughnessMap</c>.</summary>
    internal const int MapRoughness = 8;

    /// <summary>Map index: <c>metalnessMap</c>.</summary>
    internal const int MapMetalness = 9;

    /// <summary>Map index: <c>specularMap</c>.</summary>
    internal const int MapSpecular = 10;

    /// <summary>Map index: <c>gradientMap</c>.</summary>
    internal const int MapGradient = 11;

    /// <summary>Map index: <c>matcap</c>.</summary>
    internal const int MapMatcap = 12;

    /// <summary>Map index: <c>clearcoatMap</c>.</summary>
    internal const int MapClearcoat = 13;

    /// <summary>Map index: <c>clearcoatRoughnessMap</c>.</summary>
    internal const int MapClearcoatRoughness = 14;

    /// <summary>Map index: <c>clearcoatNormalMap</c>.</summary>
    internal const int MapClearcoatNormal = 15;

    /// <summary>Map index: <c>sheenColorMap</c>.</summary>
    internal const int MapSheenColor = 16;

    /// <summary>Map index: <c>sheenRoughnessMap</c>.</summary>
    internal const int MapSheenRoughness = 17;

    /// <summary>Map index: <c>specularIntensityMap</c>.</summary>
    internal const int MapSpecularIntensity = 18;

    /// <summary>Map index: <c>specularColorMap</c>.</summary>
    internal const int MapSpecularColor = 19;

    /// <summary>Number of map entries in <see cref="RaviaThreeMaterialMaps"/>.</summary>
    internal const int MapCount = 20;

    /// <summary><see cref="RaviaThreeMapEntry.Texture"/> value meaning "no texture".</summary>
    internal const uint MapNoTexture = uint.MaxValue;
}

/// <summary>A texture upload or state-only record (<c>RaviaThreeTexture</c>, 64 B, plan F2b §6.2).</summary>
/// <remarks>
/// <see cref="Data"/> is valid only during <c>submit</c>: a <see cref="DataTexture"/> array pinned for the submit or
/// the decoded-image view of <c>ravia_three_decoded_image_pixels</c>. <c>Data == 0</c> with <c>ByteLen == 0</c> is a
/// state-only record (sampler state of a resident texture of the same size and format).
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct RaviaThreeTexture
{
    /// <summary>Texture slot.</summary>
    public uint Slot;

    /// <summary>C# <c>texture.version</c>.</summary>
    public uint Version;

    /// <summary>Width in texels.</summary>
    public uint Width;

    /// <summary>Height in texels.</summary>
    public uint Height;

    /// <summary><c>ThreeAbi.Tex*</c> input format.</summary>
    public uint Format;

    /// <summary><c>ThreeAbi.TexColorSpace*</c>.</summary>
    public uint ColorSpace;

    /// <summary><c>ThreeAbi.Texf*</c> bits.</summary>
    public uint Flags;

    /// <summary><c>texture.wrapS</c>.</summary>
    public uint WrapS;

    /// <summary><c>texture.wrapT</c>.</summary>
    public uint WrapT;

    /// <summary><c>texture.magFilter</c>.</summary>
    public uint MagFilter;

    /// <summary><c>texture.minFilter</c>.</summary>
    public uint MinFilter;

    /// <summary><c>texture.anisotropy</c> (1–16).</summary>
    public uint Anisotropy;

    /// <summary>Pixel pointer, or 0 for a state-only record.</summary>
    public ulong Data;

    /// <summary>Byte length of <see cref="Data"/> (<c>width × height × input bpp</c>), or 0.</summary>
    public ulong ByteLen;
}

/// <summary>One map of a <see cref="RaviaThreeMaterialMaps"/> record (WGSL <c>MapEntry</c>, 32 B).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeMapEntry
{
    /// <summary>Texture slot, or <see cref="ThreeAbi.MapNoTexture"/>.</summary>
    public uint Texture;

    /// <summary><c>texture.channel</c> (UV channel 0 or 1).</summary>
    public uint Channel;

    /// <summary><c>texture.matrix</c> rows 0–1 as WGSL <c>mat3x2</c> columns: <c>e[0], e[1], e[3], e[4], e[6], e[7]</c>.</summary>
    public fixed float UvMatrix[6];
}

/// <summary>A material's maps (<c>RaviaThreeMaterialMaps</c>, 704 B, plan F2b §6.3): the group-2 uniform verbatim.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaThreeMaterialMaps
{
    /// <summary>Material slot.</summary>
    public uint Material;

    /// <summary>Bit <c>i</c> = map <c>i</c> present (<c>ThreeAbi.Map*</c> order).</summary>
    public uint Mask;

    /// <summary><c>material.normalScale</c>.</summary>
    public fixed float NormalScale[2];

    /// <summary><c>material.clearcoatNormalScale</c>.</summary>
    public fixed float ClearcoatNormalScale[2];

    /// <summary><c>material.bumpScale</c>.</summary>
    public float BumpScale;

    /// <summary><c>material.displacementScale</c>.</summary>
    public float DisplacementScale;

    /// <summary><c>material.displacementBias</c>.</summary>
    public float DisplacementBias;

    /// <summary><c>material.aoMapIntensity</c>.</summary>
    public float AoMapIntensity;

    /// <summary><c>material.lightMapIntensity</c>.</summary>
    public float LightMapIntensity;

    /// <summary>Must be +0.0.</summary>
    public fixed float ReservedF[3];

    /// <summary>Word 0 bit 0 selects two-channel normals. Word 1 bit 0 selects object space.</summary>
    public fixed uint Reserved[2];

    /// <summary>The 20 map entries (<c>ThreeAbi.Map*</c> order), 32 B each.</summary>
    public MapEntries Maps;

    /// <summary>The 20 <see cref="RaviaThreeMapEntry"/> values inline (fixed buffers cannot hold structs).</summary>
    [System.Runtime.CompilerServices.InlineArray(ThreeAbi.MapCount)]
    internal struct MapEntries
    {
        private RaviaThreeMapEntry _first;
    }
}
