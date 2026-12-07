using System.Runtime.InteropServices;

namespace Ravia.MapLibre.Native;

[Flags]
internal enum MlnBoundOptionFields : uint
{
    None = 0,
    Bounds = 1u << 0,
    MinZoom = 1u << 1,
    MaxZoom = 1u << 2,
    MinPitch = 1u << 3,
    MaxPitch = 1u << 4,
    Unbounded = 1u << 5,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnBoundOptions
{
    public uint Size;
    public MlnBoundOptionFields Fields;
    public MlnLatLngBounds Bounds;
    public double MinZoom;
    public double MaxZoom;
    public double MinPitch;
    public double MaxPitch;

    public static MlnBoundOptions Create() => new() { Size = (uint)sizeof(MlnBoundOptions) };
}

internal enum MlnFeatureIdType : uint
{
    String = 1,
    UInt = 2,
    Int = 3,
    Double = 4,
}

[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct MlnFeatureIdData
{
    [FieldOffset(0)] public MlnBufferView StringValue;
    [FieldOffset(0)] public ulong UIntValue;
    [FieldOffset(0)] public long IntValue;
    [FieldOffset(0)] public double DoubleValue;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnFeatureId
{
    public MlnFeatureIdType Type;
    public MlnFeatureIdData Data;
}

[Flags]
internal enum MlnFeatureStateSelectorFields : uint
{
    None = 0,
    FeatureId = 1u << 0,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnFeatureStateSelector
{
    public uint Size;
    public MlnFeatureStateSelectorFields Fields;
    public MlnBufferView SourceId;
    public MlnBufferView SourceLayerId;
    public MlnFeatureId FeatureId;
    public MlnBufferView StateKey;

    public static MlnFeatureStateSelector Create() => new() { Size = (uint)sizeof(MlnFeatureStateSelector) };
}

internal enum MlnStyleLayerVisibility : uint
{
    Visible = 0,
    None = 1,
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnStyleLayerInfo
{
    public MlnBufferView Id;
    public MlnBufferView Type;
    public MlnBufferView SourceId;
    public MlnBufferView SourceLayer;
    public double MinZoom;
    public double MaxZoom;
    public MlnStyleLayerVisibility Visibility;
}

internal enum MlnStyleSourceType : uint
{
    Unknown = 0,
    Vector = 1,
    Raster = 2,
    RasterDem = 3,
    GeoJson = 4,
    Image = 5,
    Video = 6,
}

[Flags]
internal enum MlnStyleSourceInfoFields : uint
{
    None = 0,
    TileJson = 1u << 0,
    Bounds = 1u << 1,
    TileSize = 1u << 2,
    VectorEncoding = 1u << 3,
    RasterEncoding = 1u << 4,
    GeoJson = 1u << 5,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnStyleSourceTileInfo
{
    public MlnBufferView* TileUrls;
    public nuint TileUrlCount;
    public double MinZoom;
    public double MaxZoom;
    public uint Scheme;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnStyleSourceInfo
{
    public MlnBufferView Id;
    public MlnStyleSourceType Type;
    public MlnStyleSourceInfoFields Fields;
    public byte IsVolatile;
    public MlnBufferView Attribution;
    public MlnBufferView Url;
    public MlnStyleSourceTileInfo TileJson;
    public MlnLatLngBounds Bounds;
    public uint TileSize;
    public uint VectorEncoding;
    public uint RasterEncoding;
    public MlnGeoJsonSourceOptions GeoJson;
}

internal enum MlnRuntimeEventPayloadType : uint
{
    None = 0,
    CameraChange = 1,
    LoadingFailed = 2,
    RenderFrame = 3,
    StyleImage = 4,
    TileAction = 5,
    SourceChanged = 6,
    OfflineRegionStatus = 7,
    OfflineRegionResponseError = 8,
    Glyphs = 9,
    Sprite = 10,
}

internal enum MlnCameraChangeMode : uint
{
    Immediate = 0,
    Animated = 1,
}

internal enum MlnCameraChangeSource : uint
{
    Command = 0,
    Gesture = 1,
    Momentum = 2,
}

[Flags]
internal enum MlnCameraChangePartFlags : uint
{
    None = 0,
    Pan = 1u << 0,
    Zoom = 1u << 1,
    Bearing = 1u << 2,
    Pitch = 1u << 3,
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnRuntimeEventCameraChange
{
    public MlnCameraChangeMode Mode;
    public MlnCameraChangeSource Source;
    public MlnCameraChangePartFlags Parts;
}
