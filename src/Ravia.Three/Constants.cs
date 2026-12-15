// Ported from three.js r186 (src/constants.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>Which faces of a mesh are rendered (three.js <c>FrontSide</c>/<c>BackSide</c>/<c>DoubleSide</c>).</summary>
public enum Side
{
    /// <summary>Only front faces are rendered (three.js <c>FrontSide = 0</c>).</summary>
    Front = 0,

    /// <summary>Only back faces are rendered (three.js <c>BackSide = 1</c>).</summary>
    Back = 1,

    /// <summary>Both front and back faces are rendered (three.js <c>DoubleSide = 2</c>).</summary>
    Double = 2,
}

/// <summary>
/// Color spaces. three.js uses strings (<c>''</c>, <c>'srgb'</c>, <c>'srgb-linear'</c>); Ravia uses an enum with the
/// numeric values 0, 1 and 2 in three.js declaration order.
/// </summary>
public enum ColorSpace
{
    /// <summary>No color space (three.js <c>NoColorSpace = ''</c>).</summary>
    NoColorSpace = 0,

    /// <summary>sRGB color space (three.js <c>SRGBColorSpace = 'srgb'</c>).</summary>
    SRGB = 1,

    /// <summary>sRGB-linear color space (three.js <c>LinearSRGBColorSpace = 'srgb-linear'</c>).</summary>
    LinearSRGB = 2,
}

/// <summary>Tone mapping operators (three.js <c>*ToneMapping</c> constants).</summary>
public enum ToneMapping
{
    /// <summary>No tone mapping is applied (three.js <c>NoToneMapping = 0</c>).</summary>
    None = 0,

    /// <summary>Linear tone mapping (three.js <c>LinearToneMapping = 1</c>).</summary>
    Linear = 1,

    /// <summary>Reinhard tone mapping (three.js <c>ReinhardToneMapping = 2</c>).</summary>
    Reinhard = 2,

    /// <summary>Cineon tone mapping (three.js <c>CineonToneMapping = 3</c>).</summary>
    Cineon = 3,

    /// <summary>ACES Filmic tone mapping (three.js <c>ACESFilmicToneMapping = 4</c>).</summary>
    ACESFilmic = 4,

    /// <summary>Custom tone mapping (three.js <c>CustomToneMapping = 5</c>).</summary>
    Custom = 5,

    /// <summary>AgX tone mapping (three.js <c>AgXToneMapping = 6</c>).</summary>
    AgX = 6,

    /// <summary>Khronos PBR Neutral tone mapping (three.js <c>NeutralToneMapping = 7</c>).</summary>
    Neutral = 7,
}

/// <summary>Depth packing strategies (three.js <c>*DepthPacking</c> constants).</summary>
public enum DepthPacking
{
    /// <summary>Depth stored without packing (three.js <c>BasicDepthPacking = 3200</c>).</summary>
    Basic = 3200,

    /// <summary>Depth packed into RGBA (three.js <c>RGBADepthPacking = 3201</c>).</summary>
    RGBA = 3201,

    /// <summary>Depth packed into RGB (three.js <c>RGBDepthPacking = 3202</c>).</summary>
    RGB = 3202,

    /// <summary>Depth packed into RG (three.js <c>RGDepthPacking = 3203</c>).</summary>
    RG = 3203,
}

/// <summary>Clip-space coordinate systems (three.js <c>WebGLCoordinateSystem</c>/<c>WebGPUCoordinateSystem</c>).</summary>
public enum CoordinateSystem
{
    /// <summary>WebGL coordinate system, clip-space depth in [-1, 1] (three.js <c>WebGLCoordinateSystem = 2000</c>).</summary>
    WebGL = 2000,

    /// <summary>WebGPU coordinate system, clip-space depth in [0, 1] (three.js <c>WebGPUCoordinateSystem = 2001</c>).</summary>
    WebGPU = 2001,
}

/// <summary>
/// Euler rotation orders. three.js uses the strings <c>'XYZ'</c>, <c>'YXZ'</c>, <c>'ZXY'</c>, <c>'ZYX'</c>,
/// <c>'YZX'</c> and <c>'XZY'</c>; Ravia numbers them 0..5 in that order (the order of three.js's
/// <c>Euler.setFromRotationMatrix</c> switch). The value is what <see cref="Euler.ToArray(Span{float}, int)"/> writes.
/// </summary>
public enum EulerOrder
{
    /// <summary>Rotate about X, then Y, then Z (three.js <c>'XYZ'</c>, the default).</summary>
    XYZ = 0,

    /// <summary>Order <c>'YXZ'</c>.</summary>
    YXZ = 1,

    /// <summary>Order <c>'ZXY'</c>.</summary>
    ZXY = 2,

    /// <summary>Order <c>'ZYX'</c>.</summary>
    ZYX = 3,

    /// <summary>Order <c>'YZX'</c>.</summary>
    YZX = 4,

    /// <summary>Order <c>'XZY'</c>.</summary>
    XZY = 5,
}

/// <summary>Buffer usage hints (three.js <c>*Usage</c> constants, equal to the WebGL enums).</summary>
public enum BufferUsage
{
    /// <summary>Specified once, used many times for drawing (three.js <c>StaticDrawUsage = 35044</c>).</summary>
    StaticDraw = 35044,

    /// <summary>Respecified repeatedly, used many times for drawing (three.js <c>DynamicDrawUsage = 35048</c>).</summary>
    DynamicDraw = 35048,

    /// <summary>Specified once, used at most a few times for drawing (three.js <c>StreamDrawUsage = 35040</c>).</summary>
    StreamDraw = 35040,

    /// <summary>Specified once by reading from the API, queried many times (three.js <c>StaticReadUsage = 35045</c>).</summary>
    StaticRead = 35045,

    /// <summary>Respecified repeatedly by reading from the API, queried many times (three.js <c>DynamicReadUsage = 35049</c>).</summary>
    DynamicRead = 35049,

    /// <summary>Specified once by reading from the API, queried a few times (three.js <c>StreamReadUsage = 35041</c>).</summary>
    StreamRead = 35041,

    /// <summary>Specified once by reading from the API, used many times for drawing (three.js <c>StaticCopyUsage = 35046</c>).</summary>
    StaticCopy = 35046,

    /// <summary>Respecified repeatedly by reading from the API, used many times for drawing (three.js <c>DynamicCopyUsage = 35050</c>).</summary>
    DynamicCopy = 35050,

    /// <summary>Specified once by reading from the API, used a few times for drawing (three.js <c>StreamCopyUsage = 35042</c>).</summary>
    StreamCopy = 35042,
}

/// <summary>The type of a normal map (three.js <c>TangentSpaceNormalMap</c>/<c>ObjectSpaceNormalMap</c>).</summary>
public enum NormalMapType
{
    /// <summary>Tangent-space normal map, the default (three.js <c>TangentSpaceNormalMap = 0</c>).</summary>
    TangentSpace = 0,

    /// <summary>
    /// Object-space normal map (three.js <c>ObjectSpaceNormalMap = 1</c>). Stored; renders as tangent space and counts
    /// one error (plan m10b F2b non-goal).
    /// </summary>
    ObjectSpace = 1,
}

/// <summary>
/// three.js r186 numeric texture constants (<c>src/constants.js</c>) under their three.js names, for
/// <see cref="Texture"/> mapping, wrapping, filter, format and type properties (which are <see cref="int"/>, like
/// three.js), plus aliases of the colour-space and normal-map-type enums. Values are identical to three.js, so
/// scenes ported from JavaScript keep their numbers.
/// </summary>
public static class ThreeConstants
{
    /// <summary>Multiply outgoing light by reflected color.</summary>
    public const int MultiplyOperation = 0;
    /// <summary>Blend outgoing light with reflected color.</summary>
    public const int MixOperation = 1;
    /// <summary>Add reflected light.</summary>
    public const int AddOperation = 2;

    /// <summary>Standard UV mapping, the default (three.js <c>UVMapping = 300</c>).</summary>
    public const int UVMapping = 300;

    /// <summary>Cube reflection mapping (three.js <c>CubeReflectionMapping = 301</c>).</summary>
    public const int CubeReflectionMapping = 301;

    /// <summary>Cube refraction mapping (three.js <c>CubeRefractionMapping = 302</c>; stored).</summary>
    public const int CubeRefractionMapping = 302;

    /// <summary>Equirectangular reflection mapping (three.js <c>EquirectangularReflectionMapping = 303</c>; stored).</summary>
    public const int EquirectangularReflectionMapping = 303;

    /// <summary>Equirectangular refraction mapping (three.js <c>EquirectangularRefractionMapping = 304</c>; stored).</summary>
    public const int EquirectangularRefractionMapping = 304;

    /// <summary>PMREM cube-UV reflection mapping (three.js <c>CubeUVReflectionMapping = 306</c>; stored).</summary>
    public const int CubeUVReflectionMapping = 306;

    /// <summary>The texture repeats to infinity (three.js <c>RepeatWrapping = 1000</c>).</summary>
    public const int RepeatWrapping = 1000;

    /// <summary>The last texel stretches to the edge of the mesh, the default (three.js <c>ClampToEdgeWrapping = 1001</c>).</summary>
    public const int ClampToEdgeWrapping = 1001;

    /// <summary>The texture repeats, mirrored on every repeat (three.js <c>MirroredRepeatWrapping = 1002</c>).</summary>
    public const int MirroredRepeatWrapping = 1002;

    /// <summary>Nearest-texel sampling (three.js <c>NearestFilter = 1003</c>).</summary>
    public const int NearestFilter = 1003;

    /// <summary>Nearest texel of the nearest mip level (three.js <c>NearestMipmapNearestFilter = 1004</c>).</summary>
    public const int NearestMipmapNearestFilter = 1004;

    /// <summary>Nearest texel, blended between the two nearest mip levels (three.js <c>NearestMipmapLinearFilter = 1005</c>).</summary>
    public const int NearestMipmapLinearFilter = 1005;

    /// <summary>Bilinear sampling (three.js <c>LinearFilter = 1006</c>).</summary>
    public const int LinearFilter = 1006;

    /// <summary>Bilinear sampling of the nearest mip level (three.js <c>LinearMipmapNearestFilter = 1007</c>).</summary>
    public const int LinearMipmapNearestFilter = 1007;

    /// <summary>Trilinear sampling, the default minification filter (three.js <c>LinearMipmapLinearFilter = 1008</c>).</summary>
    public const int LinearMipmapLinearFilter = 1008;

    /// <summary>8-bit unsigned texel components (three.js <c>UnsignedByteType = 1009</c>).</summary>
    public const int UnsignedByteType = 1009;

    /// <summary>8-bit signed components (three.js <c>ByteType = 1010</c>; not supported by the renderer).</summary>
    public const int ByteType = 1010;

    /// <summary>16-bit signed components (three.js <c>ShortType = 1011</c>; not supported by the renderer).</summary>
    public const int ShortType = 1011;

    /// <summary>16-bit unsigned components (three.js <c>UnsignedShortType = 1012</c>; not supported by the renderer).</summary>
    public const int UnsignedShortType = 1012;

    /// <summary>32-bit signed components (three.js <c>IntType = 1013</c>; not supported by the renderer).</summary>
    public const int IntType = 1013;

    /// <summary>32-bit unsigned components (three.js <c>UnsignedIntType = 1014</c>; not supported by the renderer).</summary>
    public const int UnsignedIntType = 1014;

    /// <summary>32-bit float components (three.js <c>FloatType = 1015</c>; uploaded as 16-bit float, plan m10b F2b D3).</summary>
    public const int FloatType = 1015;

    /// <summary>16-bit float components (three.js <c>HalfFloatType = 1016</c>).</summary>
    public const int HalfFloatType = 1016;

    /// <summary>Alpha-only format (three.js <c>AlphaFormat = 1021</c>; not supported by the renderer).</summary>
    public const int AlphaFormat = 1021;

    /// <summary>RGB format (three.js <c>RGBFormat = 1022</c>; not supported by the renderer).</summary>
    public const int RGBFormat = 1022;

    /// <summary>RGBA format, the default (three.js <c>RGBAFormat = 1023</c>).</summary>
    public const int RGBAFormat = 1023;

    /// <summary>Depth format (three.js <c>DepthFormat = 1026</c> with public depth targets deferred to M10f).</summary>
    public const int DepthFormat = 1026;

    /// <summary>Depth-stencil format (three.js <c>DepthStencilFormat = 1027</c>).</summary>
    public const int DepthStencilFormat = 1027;

    /// <summary>Single red channel (three.js <c>RedFormat = 1028</c>).</summary>
    public const int RedFormat = 1028;

    /// <summary>Single red integer channel (three.js <c>RedIntegerFormat = 1029</c>; not supported by the renderer).</summary>
    public const int RedIntegerFormat = 1029;

    /// <summary>Red and green channels (three.js <c>RGFormat = 1030</c>).</summary>
    public const int RGFormat = 1030;

    /// <summary>Red and green integer channels (three.js <c>RGIntegerFormat = 1031</c>; not supported by the renderer).</summary>
    public const int RGIntegerFormat = 1031;

    /// <summary>RGB integer channels (three.js <c>RGBIntegerFormat = 1032</c>; not supported by the renderer).</summary>
    public const int RGBIntegerFormat = 1032;

    /// <summary>RGBA integer channels (three.js <c>RGBAIntegerFormat = 1033</c>; not supported by the renderer).</summary>
    public const int RGBAIntegerFormat = 1033;

    /// <summary>No colour space: data is used as is, the <see cref="Texture"/> default (three.js <c>NoColorSpace = ''</c>).</summary>
    public const ColorSpace NoColorSpace = ColorSpace.NoColorSpace;

    /// <summary>sRGB: colour textures are decoded to linear when sampled (three.js <c>SRGBColorSpace = 'srgb'</c>).</summary>
    public const ColorSpace SRGBColorSpace = ColorSpace.SRGB;

    /// <summary>Linear sRGB (three.js <c>LinearSRGBColorSpace = 'srgb-linear'</c>).</summary>
    public const ColorSpace LinearSRGBColorSpace = ColorSpace.LinearSRGB;

    /// <summary>Tangent-space normal map (three.js <c>TangentSpaceNormalMap = 0</c>).</summary>
    public const NormalMapType TangentSpaceNormalMap = NormalMapType.TangentSpace;

    /// <summary>Object-space normal map (three.js <c>ObjectSpaceNormalMap = 1</c>).</summary>
    public const NormalMapType ObjectSpaceNormalMap = NormalMapType.ObjectSpace;
}
