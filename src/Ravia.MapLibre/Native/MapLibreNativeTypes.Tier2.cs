using System.Runtime.InteropServices;

namespace Ravia.MapLibre.Native;

[Flags]
internal enum MlnGeoJsonSourceOptionFields : uint
{
    None = 0,
    MinZoom = 1u << 0,
    MaxZoom = 1u << 1,
    Tolerance = 1u << 2,
    ClusterMaxZoom = 1u << 3,
    Buffer = 1u << 4,
    ClusterRadius = 1u << 5,
    ClusterMinPoints = 1u << 6,
    LineMetrics = 1u << 7,
    Cluster = 1u << 8,
}

[Flags]
internal enum MlnSourceFeatureQueryOptionFields : uint
{
    None = 0,
    SourceLayerIds = 1u << 0,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnSourceFeatureQueryOptions
{
    public uint Size;
    public MlnSourceFeatureQueryOptionFields Fields;
    public MlnBufferView* SourceLayerIds;
    public nuint SourceLayerIdCount;
    public MlnBufferView Filter;

    public static MlnSourceFeatureQueryOptions Create() =>
        new() { Size = (uint)sizeof(MlnSourceFeatureQueryOptions) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnSourceFeature
{
    public MlnBufferView Feature;
    public MlnBufferView SourceLayerId;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnPremultipliedRgba8Image
{
    public uint Size;
    public uint Width;
    public uint Height;
    public uint Stride;
    public byte* Pixels;
    public nuint ByteLength;

    public static MlnPremultipliedRgba8Image Create(uint width, uint height, uint stride, byte* pixels, nuint byteLength) =>
        new()
        {
            Size = (uint)sizeof(MlnPremultipliedRgba8Image),
            Width = width,
            Height = height,
            Stride = stride,
            Pixels = pixels,
            ByteLength = byteLength,
        };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnImageStretch
{
    public float From;
    public float To;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnImageContent
{
    public float Left;
    public float Top;
    public float Right;
    public float Bottom;
}

internal enum MlnStyleImageTextFit : uint
{
    StretchOrShrink = 0,
    StretchOnly = 1,
    Proportional = 2,
}

[Flags]
internal enum MlnStyleImageOptionFields : uint
{
    None = 0,
    PixelRatio = 1u << 0,
    Sdf = 1u << 1,
    StretchX = 1u << 2,
    StretchY = 1u << 3,
    Content = 1u << 4,
    TextFitWidth = 1u << 5,
    TextFitHeight = 1u << 6,
    KeepUnused = 1u << 7,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnStyleImageOptions
{
    public uint Size;
    public MlnStyleImageOptionFields Fields;
    public MlnImageStretch* StretchX;
    public nuint StretchXCount;
    public MlnImageStretch* StretchY;
    public nuint StretchYCount;
    public MlnImageContent Content;
    public MlnStyleImageTextFit TextFitWidth;
    public MlnStyleImageTextFit TextFitHeight;
    public float PixelRatio;
    public byte Sdf;
    public byte KeepUnused;

    public static MlnStyleImageOptions Create() =>
        new() { Size = (uint)sizeof(MlnStyleImageOptions) };
}

[Flags]
internal enum MlnStyleImageInfoFields : uint
{
    None = 0,
    Content = 1u << 0,
    TextFitWidth = 1u << 1,
    TextFitHeight = 1u << 2,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnStyleImageInfo
{
    public uint Width;
    public uint Height;
    public MlnStyleImageInfoFields Fields;
    public MlnBufferView Pixels;
    public MlnImageStretch* StretchX;
    public nuint StretchXCount;
    public MlnImageStretch* StretchY;
    public nuint StretchYCount;
    public MlnImageContent Content;
    public MlnStyleImageTextFit TextFitWidth;
    public MlnStyleImageTextFit TextFitHeight;
    public float PixelRatio;
    public byte Sdf;
    public byte KeepUnused;
}

internal enum MlnResourceKind : uint
{
    Unknown = 0,
    Style = 1,
    Source = 2,
    Tile = 3,
    Glyphs = 4,
    SpriteImage = 5,
    SpriteJson = 6,
    Image = 7,
    Plugin = 8,
}

[Flags]
internal enum MlnResourceKindFlags : uint
{
    All = 0,
    Unknown = 1u << 0,
    Style = 1u << 1,
    Source = 1u << 2,
    Tile = 1u << 3,
    Glyphs = 1u << 4,
    SpriteImage = 1u << 5,
    SpriteJson = 1u << 6,
    Image = 1u << 7,
    Plugin = 1u << 8,
}

[Flags]
internal enum MlnUrlMatchFlags : uint
{
    Exact = 0,
    Glob = 1u << 0,
}

internal enum MlnResourceErrorReason : uint
{
    Other = 0,
    NotFound = 1,
    Server = 2,
    Connection = 3,
    RateLimit = 4,
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnHttpHeader
{
    public MlnBufferView Name;
    public MlnBufferView Value;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnHttpHeaderRule
{
    public uint Size;
    public MlnResourceKindFlags Kinds;
    public MlnUrlMatchFlags Flags;
    public MlnBufferView Url;
    public MlnHttpHeader* Headers;
    public nuint HeaderCount;

    public static MlnHttpHeaderRule Create() =>
        new() { Size = (uint)sizeof(MlnHttpHeaderRule) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnHttpHeaderTransformResponse
{
    public uint Size;
    public nint Context;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnHttpHeaderTransform
{
    public uint Size;
    public nint Callback;
    public nint UserData;
    public nint ReleaseUserData;
    public MlnHttpHeaderRule* Rules;
    public nuint RuleCount;

    public static MlnHttpHeaderTransform Create() =>
        new() { Size = (uint)sizeof(MlnHttpHeaderTransform) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnUrlQueryParameter
{
    public MlnBufferView Name;
    public MlnBufferView Value;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnResourceTransformRule
{
    public uint Size;
    public MlnResourceKindFlags Kinds;
    public MlnUrlMatchFlags Flags;
    public MlnBufferView Url;
    public MlnUrlQueryParameter* Parameters;
    public nuint ParameterCount;

    public static MlnResourceTransformRule Create() =>
        new() { Size = (uint)sizeof(MlnResourceTransformRule) };
}

[Flags]
internal enum MlnResourceTransformErrorFields : uint
{
    None = 0,
    RetryAfter = 1u << 0,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnResourceTransformError
{
    public uint Size;
    public MlnResourceTransformErrorFields Fields;
    public MlnResourceErrorReason Reason;
    public MlnBufferView Message;
    public long RetryAfterUnixMs;

    public static MlnResourceTransformError Create(MlnResourceErrorReason reason, MlnBufferView message) =>
        new()
        {
            Size = (uint)sizeof(MlnResourceTransformError),
            Fields = MlnResourceTransformErrorFields.None,
            Reason = reason,
            Message = message,
            RetryAfterUnixMs = 0,
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnResourceTransform
{
    public uint Size;
    public nint Callback;
    public nint UserData;
    public nint ReleaseUserData;
    public ulong Queue;
    public MlnResourceTransformRule* Rules;
    public nuint RuleCount;

    public static MlnResourceTransform Create() =>
        new() { Size = (uint)sizeof(MlnResourceTransform) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnRuntimeEventStyleImage
{
    public MlnBufferView ImageId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnRuntimeEventSourceChanged
{
    public MlnBufferView SourceId;
}
