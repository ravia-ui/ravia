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
