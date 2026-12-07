using System.Runtime.InteropServices;

namespace Ravia.MapLibre.Native;

internal enum MlnNetworkStatus : uint
{
    Online = 1,
    Offline = 2,
}

internal enum MlnCacheDatabaseOperation : uint
{
    Clear = 1,
    Invalidate = 2,
    Pack = 3,
    Reset = 4,
}

internal enum MlnOfflineRegionDefinitionType : uint
{
    TilePyramid = 1,
    Geometry = 2,
}

internal enum MlnOfflineRegionDownloadState : uint
{
    Inactive = 0,
    Active = 1,
}

[Flags]
internal enum MlnOfflineRegionExpiryFields : uint
{
    None = 0,
    StaleAfter = 1u << 0,
    UsableOfflineUntil = 1u << 1,
}

internal enum MlnTerrainSkirtLength : uint
{
    Auto = 0,
    None = 1,
}

internal enum MlnRuntimeEventSourceType : uint
{
    Runtime = 0,
    Map = 1,
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnOfflineTilePyramidRegionDefinition
{
    public MlnBufferView StyleUrl;
    public MlnLatLngBounds Bounds;
    public double MinZoom;
    public double MaxZoom;
    public float PixelRatio;
    public byte IncludeIdeographs;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnOfflineGeometryRegionDefinition
{
    public MlnBufferView StyleUrl;
    public MlnBufferView Geometry;
    public double MinZoom;
    public double MaxZoom;
    public float PixelRatio;
    public byte IncludeIdeographs;
}

[StructLayout(LayoutKind.Explicit, Size = 72)]
internal struct MlnOfflineRegionDefinitionData
{
    [FieldOffset(0)] public MlnOfflineTilePyramidRegionDefinition TilePyramid;
    [FieldOffset(0)] public MlnOfflineGeometryRegionDefinition Geometry;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnOfflineRegionDefinition
{
    public uint Size;
    public MlnOfflineRegionDefinitionType Type;
    public MlnOfflineRegionDefinitionData Data;

    public static MlnOfflineRegionDefinition CreateTilePyramid(in MlnOfflineTilePyramidRegionDefinition tilePyramid) =>
        new()
        {
            Size = (uint)sizeof(MlnOfflineRegionDefinition),
            Type = MlnOfflineRegionDefinitionType.TilePyramid,
            Data = new MlnOfflineRegionDefinitionData { TilePyramid = tilePyramid },
        };

    public static MlnOfflineRegionDefinition CreateGeometry(in MlnOfflineGeometryRegionDefinition geometry) =>
        new()
        {
            Size = (uint)sizeof(MlnOfflineRegionDefinition),
            Type = MlnOfflineRegionDefinitionType.Geometry,
            Data = new MlnOfflineRegionDefinitionData { Geometry = geometry },
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnOfflineRegionInfo
{
    public long Id;
    public MlnOfflineRegionDefinition Definition;
    public byte* Metadata;
    public nuint MetadataSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnOfflineRegionStatus
{
    public MlnOfflineRegionDownloadState DownloadState;
    public ulong CompletedResourceCount;
    public ulong CompletedResourceSize;
    public ulong CompletedTileCount;
    public ulong RequiredTileCount;
    public ulong CompletedTileSize;
    public ulong RequiredResourceCount;
    public byte RequiredResourceCountIsPrecise;
    public byte Complete;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnOfflineRegionExpiry
{
    public MlnOfflineRegionExpiryFields Fields;
    public long StaleAfterUnixMs;
    public long UsableOfflineUntilUnixMs;
    public ulong StaleResourceCount;
    public ulong UnusableResourceCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnRuntimeEventOfflineRegionStatus
{
    public long RegionId;
    public MlnOfflineRegionStatus Status;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnRuntimeEventOfflineRegionResponseError
{
    public long RegionId;
    public MlnResourceErrorReason Reason;
}
