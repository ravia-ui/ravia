using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.MapLibre.Native;

/// <summary>Native status codes returned by <c>maplibre-native-c</c> <c>v0.202612.2</c>.</summary>
internal enum MlnStatus : int
{
    Ok = 0,
    InvalidArgument = -1,
    InvalidState = -2,
    WrongThread = -3,
    Unsupported = -4,
    NativeError = -5,
    Cancelled = -6,
    Busy = -7,
    TargetLost = -8,
    NotFound = -10,
    AlreadyExists = -11,
}

internal enum MlnMapMode : uint
{
    Continuous = 0,
    Static = 1,
    Tile = 2,
}

internal enum MlnProjectionType : uint
{
    Mercator = 0,
    VerticalPerspective = 1,
    Globe = 2,
}

internal enum MlnRenderTargetKind : uint
{
    Offscreen = 1,
    ExportedRing = 16,
}

internal enum MlnRenderDriverKind : uint
{
    CoreWorker = 1,
    CallerGraphicsThread = 2,
}

[Flags]
internal enum MlnGpuSyncKindFlags : uint
{
    None = 0,
    CpuComplete = 1u << 0,
}

internal enum MlnGpuSyncKind : uint
{
    CpuComplete = 0,
}

[Flags]
internal enum MlnGpuExportKindFlags : uint
{
    None = 0,
    IoSurface = 1u << 0,
    DmaBuf = 1u << 1,
    AndroidHardwareBuffer = 1u << 2,
    DxgiSharedHandle = 1u << 3,
}

internal enum MlnRenderSessionState : uint
{
    Attaching = 1,
    Attached = 2,
    Detaching = 3,
    Detached = 4,
    Failed = 5,
    Abandoned = 6,
}

internal enum MlnRenderResult : uint
{
    Rendered = 0,
    NoUpdate = 1,
    TargetNotReady = 2,
    Superseded = 3,
    Failed = 4,
}

internal enum MlnRuntimeEventType : uint
{
    MapCameraWillChange = 1,
    MapCameraIsChanging = 2,
    MapCameraDidChange = 3,
    MapStyleLoaded = 4,
    MapLoadingStarted = 5,
    MapLoadingFinished = 6,
    MapLoadingFailed = 7,
    MapIdle = 8,
    MapRenderError = 9,
    MapStyleImageMissing = 14,
    MapSourceChanged = 16,
    OfflineRegionStatusChanged = 17,
    OfflineRegionResponseError = 18,
}

[Flags]
internal enum MlnRuntimeEventFlags : ulong
{
    None = 0,
    MapCameraWillChange = 1UL << (int)MlnRuntimeEventType.MapCameraWillChange,
    MapCameraDidChange = 1UL << (int)MlnRuntimeEventType.MapCameraDidChange,
    MapStyleLoaded = 1UL << (int)MlnRuntimeEventType.MapStyleLoaded,
    MapLoadingFinished = 1UL << (int)MlnRuntimeEventType.MapLoadingFinished,
    MapLoadingFailed = 1UL << (int)MlnRuntimeEventType.MapLoadingFailed,
    MapIdle = 1UL << (int)MlnRuntimeEventType.MapIdle,
    MapRenderError = 1UL << (int)MlnRuntimeEventType.MapRenderError,
    MapStyleImageMissing = 1UL << (int)MlnRuntimeEventType.MapStyleImageMissing,
    MapSourceChanged = 1UL << (int)MlnRuntimeEventType.MapSourceChanged,
    OfflineRegionStatusChanged = 1UL << (int)MlnRuntimeEventType.OfflineRegionStatusChanged,
    OfflineRegionResponseError = 1UL << (int)MlnRuntimeEventType.OfflineRegionResponseError,
    AllRuntimeEvents = OfflineRegionStatusChanged | OfflineRegionResponseError,
    DefaultSubscription =
        MapCameraWillChange |
        MapCameraDidChange |
        MapStyleLoaded |
        MapLoadingFinished |
        MapLoadingFailed |
        MapIdle |
        MapRenderError |
        MapStyleImageMissing |
        MapSourceChanged,
}

[Flags]
internal enum MlnMapOptionFields : uint
{
    None = 0,
    EventMask = 1u << 0,
    TileCacheEnabled = 1u << 1,
    SystemFontsEnabled = 1u << 2,
    LocalIdeographsEnabled = 1u << 3,
    TerrainSkirtLength = 1u << 4,
    TerrainDrapeMemoryLimit = 1u << 5,
}

[Flags]
internal enum MlnMapTileOptionFields : uint
{
    None = 0,
    PrefetchZoomDelta = 1u << 0,
    LodMinRadius = 1u << 1,
    LodScale = 1u << 2,
    LodPitchThreshold = 1u << 3,
    LodZoomShift = 1u << 4,
    LodMode = 1u << 5,
}

[Flags]
internal enum MlnCameraOptionFields : uint
{
    None = 0,
    Center = 1u << 0,
    Zoom = 1u << 1,
    Bearing = 1u << 2,
    Pitch = 1u << 3,
    CenterAltitude = 1u << 4,
    Padding = 1u << 5,
    Anchor = 1u << 6,
    Roll = 1u << 7,
    Fov = 1u << 8,
}

[Flags]
internal enum MlnAnimationOptionFields : uint
{
    None = 0,
    Duration = 1u << 0,
    Velocity = 1u << 1,
    MinZoom = 1u << 2,
    Easing = 1u << 3,
    TransitionId = 1u << 4,
    MaxDuration = 1u << 5,
}

internal enum MlnCameraUpdateMode : uint
{
    Jump = 0,
    Ease = 1,
    Fly = 2,
}

[Flags]
internal enum MlnCameraDeltaFields : uint
{
    None = 0,
    Offset = 1u << 0,
    Scale = 1u << 1,
    Bearing = 1u << 2,
    Pitch = 1u << 3,
    Anchor = 1u << 4,
}

[Flags]
internal enum MlnCameraFitOptionFields : uint
{
    None = 0,
    Margin = 1u << 0,
    Padding = 1u << 1,
    Bearing = 1u << 2,
    Pitch = 1u << 3,
    MaxZoom = 1u << 4,
}

internal enum MlnRenderedQueryGeometryType : uint
{
    Point = 1,
    Box = 2,
    LineString = 3,
}

[Flags]
internal enum MlnRenderedFeatureQueryOptionFields : uint
{
    None = 0,
    LayerIds = 1u << 0,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnBufferView
{
    public byte* Data;
    public nuint Size;

    public static MlnBufferView FromPointer(byte* ptr, int length) =>
        new() { Data = ptr, Size = length > 0 ? (nuint)length : 0 };

    public string DecodeUtf8()
    {
        if (Data is null || Size == 0)
        {
            return string.Empty;
        }

        int len = Size > (nuint)int.MaxValue ? int.MaxValue : (int)Size;
        return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(Data, len));
    }
}

[InlineArray(4096)]
internal struct MlnDiagnosticMessageBuffer
{
    private byte _element0;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnDiagnostic
{
    public uint Size;
    public MlnDiagnosticMessageBuffer Message;

    public static MlnDiagnostic Create() => new() { Size = (uint)sizeof(MlnDiagnostic) };

    public string GetMessage()
    {
        ReadOnlySpan<byte> span = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<MlnDiagnosticMessageBuffer, byte>(ref Message), 4096);
        int nul = span.IndexOf((byte)0);
        if (nul <= 0)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(span.Slice(0, nul));
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnWake
{
    public nint Callback;
    public nint UserData;
    public nint ReleaseUserData;
    public ulong Queue;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnCompletion
{
    public uint Size;
    public nint Callback;
    public nint UserData;
    public nint ReleaseUserData;
    public ulong Queue;

    public static MlnCompletion Create(nint callback, nint userData, nint releaseUserData = 0) =>
        new()
        {
            Size = (uint)sizeof(MlnCompletion),
            Callback = callback,
            UserData = userData,
            ReleaseUserData = releaseUserData,
            Queue = 0,
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnCompletionResult
{
    public uint Size;
    public MlnStatus Status;
    public uint ValueSize;
    public ulong Generation;
    public ulong RenderUpdateGeneration;
    public MlnBufferView Diagnostic;
    public byte* Value;
    public nuint ValueCount;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnRuntimeOptions
{
    public uint Size;
    public MlnBufferView AssetPath;
    public MlnBufferView CachePath;
    public ulong Registry;
    public MlnBufferView UserAgent;

    public static MlnRuntimeOptions Create() => new() { Size = (uint)sizeof(MlnRuntimeOptions) };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnRuntimeEventHandler
{
    public uint Size;
    public nint Callback;
    public nint UserData;
    public nint ReleaseUserData;
    public ulong Queue;

    public static MlnRuntimeEventHandler Create(nint callback, nint userData, nint releaseUserData = 0) =>
        new()
        {
            Size = (uint)sizeof(MlnRuntimeEventHandler),
            Callback = callback,
            UserData = userData,
            ReleaseUserData = releaseUserData,
            Queue = 0,
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnEventBatchView
{
    public uint Size;
    public uint EventSize;
    public byte* Events;
    public nuint EventCount;
}

[StructLayout(LayoutKind.Explicit, Size = 120)]
internal struct MlnRuntimeEvent
{
    [FieldOffset(0)] public MlnRuntimeEventType Type;
    [FieldOffset(4)] public uint SourceType;
    [FieldOffset(8)] public ulong Source;
    [FieldOffset(16)] public ulong Generation;
    [FieldOffset(24)] public MlnRuntimeEventPayloadType PayloadType;
    [FieldOffset(32)] public MlnBufferView Message;
    [FieldOffset(48)] public MlnRuntimeEventCameraChange CameraChange;
    [FieldOffset(48)] public MlnRuntimeEventStyleImage StyleImage;
    [FieldOffset(48)] public MlnRuntimeEventSourceChanged SourceChanged;
    [FieldOffset(48)] public MlnRuntimeEventOfflineRegionStatus OfflineRegionStatus;
    [FieldOffset(48)] public MlnRuntimeEventOfflineRegionResponseError OfflineRegionResponseError;
    [FieldOffset(48)] private ulong _payloadAlignAnchor;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnLatLng
{
    public double Latitude;
    public double Longitude;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnLatLngBounds
{
    public MlnLatLng Southwest;
    public MlnLatLng Northeast;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnScreenPoint
{
    public double X;
    public double Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnScreenBox
{
    public MlnScreenPoint Min;
    public MlnScreenPoint Max;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnEdgeInsets
{
    public double Top;
    public double Left;
    public double Bottom;
    public double Right;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnLogicalSize
{
    public uint Width;
    public uint Height;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnLogicalExtent
{
    public uint Width;
    public uint Height;
    public double ScaleFactor;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnMapOptions
{
    public uint Size;
    public MlnMapOptionFields Fields;
    public MlnLogicalExtent InitialExtent;
    public MlnMapMode MapMode;
    public MlnRuntimeEventFlags EventMask;
    public byte TileCacheEnabled;
    public MlnBufferView FallbackFontFaces;
    public byte SystemFontsEnabled;
    public byte LocalIdeographsEnabled;
    public uint TerrainSkirtLength;
    public ulong TerrainDrapeMemoryLimit;

    public static MlnMapOptions Create(uint width, uint height, double scaleFactor, bool tileCacheEnabled = false) =>
        new()
        {
            Size = (uint)sizeof(MlnMapOptions),
            Fields = MlnMapOptionFields.EventMask | MlnMapOptionFields.TileCacheEnabled | MlnMapOptionFields.SystemFontsEnabled,
            InitialExtent = new MlnLogicalExtent { Width = width, Height = height, ScaleFactor = scaleFactor },
            MapMode = MlnMapMode.Continuous,
            EventMask = MlnRuntimeEventFlags.DefaultSubscription,
            TileCacheEnabled = tileCacheEnabled ? (byte)1 : (byte)0,
            SystemFontsEnabled = 1,
            LocalIdeographsEnabled = 0,
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnMapTileOptions
{
    public uint Size;
    public MlnMapTileOptionFields Fields;
    public uint PrefetchZoomDelta;
    public double LodMinRadius;
    public double LodScale;
    public double LodPitchThreshold;
    public double LodZoomShift;
    public uint LodMode;

    public static MlnMapTileOptions CreatePrefetchZoomDelta(uint prefetchZoomDelta) =>
        new()
        {
            Size = (uint)sizeof(MlnMapTileOptions),
            Fields = MlnMapTileOptionFields.PrefetchZoomDelta,
            PrefetchZoomDelta = prefetchZoomDelta,
        };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnCamera
{
    public MlnLatLng Center;
    public double CenterAltitude;
    public MlnEdgeInsets Padding;
    public double Zoom;
    public double Bearing;
    public double Pitch;
    public double Roll;
    public double FieldOfView;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnCameraOptions
{
    public uint Size;
    public MlnCameraOptionFields Fields;
    public MlnLatLng Center;
    public double CenterAltitude;
    public MlnEdgeInsets Padding;
    public MlnScreenPoint Anchor;
    public double Zoom;
    public double Bearing;
    public double Pitch;
    public double Roll;
    public double FieldOfView;

    public static MlnCameraOptions Create() => new() { Size = (uint)sizeof(MlnCameraOptions) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnUnitBezier
{
    public double X1;
    public double Y1;
    public double X2;
    public double Y2;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnCameraTransitionHandler
{
    public nint Callback;
    public nint UserData;
    public nint ReleaseUserData;
    public ulong Queue;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnAnimationOptions
{
    public MlnAnimationOptionFields Fields;
    public double DurationMs;
    public double Velocity;
    public double MinZoom;
    public double MaxDurationMs;
    public MlnUnitBezier Easing;
    public ulong TransitionId;
    public MlnCameraTransitionHandler EndHandler;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnCameraUpdate
{
    public uint Size;
    public MlnCameraUpdateMode Mode;
    public MlnCameraOptions Camera;
    public MlnAnimationOptions Animation;

    public static MlnCameraUpdate Create(MlnCameraUpdateMode mode) =>
        new()
        {
            Size = (uint)sizeof(MlnCameraUpdate),
            Mode = mode,
            Camera = MlnCameraOptions.Create(),
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnCameraDelta
{
    public uint Size;
    public MlnCameraDeltaFields Fields;
    public MlnScreenPoint Offset;
    public double Scale;
    public double Bearing;
    public double Pitch;
    public MlnScreenPoint Anchor;
    public MlnAnimationOptions Animation;

    public static MlnCameraDelta Create() => new() { Size = (uint)sizeof(MlnCameraDelta) };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnCameraFitOptions
{
    public uint Size;
    public MlnCameraFitOptionFields Fields;
    public MlnEdgeInsets Margin;
    public MlnEdgeInsets Padding;
    public double Bearing;
    public double Pitch;
    public double MaxZoom;

    public static MlnCameraFitOptions Create() => new() { Size = (uint)sizeof(MlnCameraFitOptions) };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnCameraFitUpdate
{
    public uint Size;
    public MlnCameraUpdateMode Mode;
    public MlnCameraFitOptions Fit;
    public MlnAnimationOptions Animation;

    public static MlnCameraFitUpdate Create(MlnCameraUpdateMode mode) =>
        new()
        {
            Size = (uint)sizeof(MlnCameraFitUpdate),
            Mode = mode,
            Fit = MlnCameraFitOptions.Create(),
        };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnProjectionModeOpaque
{
    private ulong _p0;
    private ulong _p1;
    private ulong _p2;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnMapViewport
{
    public uint NorthOrientation;
    public uint ConstrainMode;
    public MlnEdgeInsets FrustumOffset;
    public byte CenterClampedToGround;
    public byte GlobeFreeBearing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnProjectionDefinition
{
    public MlnProjectionType From;
    public MlnProjectionType To;
    public double Transition;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnMapView
{
    public uint Size;
    public MlnCamera Camera;
    public MlnLogicalExtent Extent;
    public MlnProjectionModeOpaque ProjectionMode;
    public MlnMapViewport Viewport;
    public MlnProjectionDefinition Projection;
}

[InlineArray(16)]
internal struct MlnMat4
{
    private double _m0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnFrameProjection
{
    public MlnMat4 Matrix;
    public uint ClipDepthRange;
    public double NearDistance;
    public double FarDistance;
    public double FarDepth;
    public byte Globe;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnRenderFrameResult
{
    public uint Size;
    public MlnRenderResult Disposition;
    public ulong Token;
    public ulong MapUpdateGeneration;
    public ulong Generation;
    public ulong FrameGeneration;
    public byte NeedsRepaint;
    public MlnMapView View;
    public MlnFrameProjection FrameProjection;
    public uint Mode;

    public static MlnRenderFrameResult Create() => new() { Size = (uint)sizeof(MlnRenderFrameResult) };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnRenderFrameBatchView
{
    public uint Size;
    public uint ResultSize;
    public byte* Results;
    public nuint ResultCount;

    public static MlnRenderFrameBatchView Create() => new() { Size = (uint)sizeof(MlnRenderFrameBatchView) };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnRenderSessionAttachOptions
{
    public uint Size;
    public MlnRenderDriverKind Driver;
    public MlnGpuSyncKindFlags ProducerSyncKinds;
    public MlnWake FrameWake;
    public MlnWake RedrawWake;
    public MlnWake DriverWorkWake;
    public byte KeepDepth;

    public static MlnRenderSessionAttachOptions Create() =>
        new()
        {
            Size = (uint)sizeof(MlnRenderSessionAttachOptions),
            Driver = MlnRenderDriverKind.CoreWorker,
            ProducerSyncKinds = MlnGpuSyncKindFlags.CpuComplete,
            KeepDepth = 0,
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnRenderSessionSnapshot
{
    public uint Size;
    public MlnRenderSessionState State;
    public MlnLogicalExtent Extent;
    public ulong Generation;
    public ulong FrameGeneration;
    public uint AcquiredFrameCount;
    public MlnStatus FailureStatus;
    public byte HasTarget;

    public static MlnRenderSessionSnapshot Create() => new() { Size = (uint)sizeof(MlnRenderSessionSnapshot) };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnFrameDemand
{
    public uint Size;
    public uint Flags;
    public ulong Token;

    public static MlnFrameDemand Create(ulong token) =>
        new() { Size = (uint)sizeof(MlnFrameDemand), Flags = 0, Token = token };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnGpuSync
{
    public uint Size;
    public MlnGpuSyncKind Kind;
    public ulong Handle;
    public ulong Value;

    public static MlnGpuSync CpuComplete() =>
        new() { Size = (uint)sizeof(MlnGpuSync), Kind = MlnGpuSyncKind.CpuComplete, Handle = 0, Value = 0 };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnOffscreenTarget
{
    public MlnLogicalSize LogicalSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnExportedRingTarget
{
    public MlnLogicalSize LogicalSize;
    public uint TextureCount;
    public MlnGpuExportKindFlags ExportKinds;
    public nint DmaBufFormats;
    public nuint DmaBufFormatCount;
    public ulong AndroidHardwareBufferUsage;
}

[StructLayout(LayoutKind.Explicit, Size = 88)]
internal unsafe struct MlnRenderTarget
{
    [FieldOffset(0)] public uint Size;
    [FieldOffset(4)] public MlnRenderTargetKind Kind;
    [FieldOffset(8)] public MlnOffscreenTarget Offscreen;
    [FieldOffset(8)] public MlnExportedRingTarget ExportedRing;

    public static MlnRenderTarget CreateOffscreen(uint width, uint height) =>
        new()
        {
            Size = (uint)sizeof(MlnRenderTarget),
            Kind = MlnRenderTargetKind.Offscreen,
            Offscreen = new MlnOffscreenTarget { LogicalSize = new MlnLogicalSize { Width = width, Height = height } },
        };

    public static MlnRenderTarget CreateExportedRingIoSurface(uint width, uint height, uint textureCount = 3) =>
        new()
        {
            Size = (uint)sizeof(MlnRenderTarget),
            Kind = MlnRenderTargetKind.ExportedRing,
            ExportedRing = new MlnExportedRingTarget
            {
                LogicalSize = new MlnLogicalSize { Width = width, Height = height },
                TextureCount = textureCount,
                ExportKinds = MlnGpuExportKindFlags.IoSurface,
            },
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnIoSurfaceFrame
{
    public uint Size;
    public uint Width;
    public uint Height;
    public double ScaleFactor;
    public uint Slot;
    public nint Surface;

    public static MlnIoSurfaceFrame Create() => new() { Size = (uint)sizeof(MlnIoSurfaceFrame) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnTextureImageInfo
{
    public uint Width;
    public uint Height;
    public uint Stride;
    public nuint ByteLength;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnTextureReadbackResult
{
    public MlnBufferView Data;
    public MlnTextureImageInfo Info;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal unsafe struct MlnRenderedQueryGeometry
{
    [FieldOffset(0)] public uint Size;
    [FieldOffset(4)] public MlnRenderedQueryGeometryType Type;
    [FieldOffset(8)] public MlnScreenPoint Point;
    [FieldOffset(8)] public MlnScreenBox Box;

    public static MlnRenderedQueryGeometry FromPoint(double x, double y) =>
        new()
        {
            Size = (uint)sizeof(MlnRenderedQueryGeometry),
            Type = MlnRenderedQueryGeometryType.Point,
            Point = new MlnScreenPoint { X = x, Y = y },
        };

    public static MlnRenderedQueryGeometry FromBox(double minX, double minY, double maxX, double maxY) =>
        new()
        {
            Size = (uint)sizeof(MlnRenderedQueryGeometry),
            Type = MlnRenderedQueryGeometryType.Box,
            Box = new MlnScreenBox
            {
                Min = new MlnScreenPoint { X = minX, Y = minY },
                Max = new MlnScreenPoint { X = maxX, Y = maxY },
            },
        };
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnRenderedFeatureQueryOptions
{
    public uint Size;
    public MlnRenderedFeatureQueryOptionFields Fields;
    public MlnBufferView* LayerIds;
    public nuint LayerIdCount;
    public MlnBufferView Filter;

    public static MlnRenderedFeatureQueryOptions Create() =>
        new() { Size = (uint)sizeof(MlnRenderedFeatureQueryOptions) };
}

[StructLayout(LayoutKind.Sequential)]
internal struct MlnRenderedFeature
{
    public MlnBufferView Feature;
    public MlnBufferView LayerId;
    public MlnBufferView SourceId;
    public MlnBufferView SourceLayerId;
    public MlnBufferView State;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MlnGeoJsonSourceOptions
{
    public uint Size;
    public uint Fields;
    public double MinZoom;
    public double MaxZoom;
    public double Tolerance;
    public double ClusterMaxZoom;
    public MlnBufferView ClusterProperties;
    public uint Buffer;
    public uint ClusterRadius;
    public ulong ClusterMinPoints;
    public byte LineMetrics;
    public byte Cluster;

    public static MlnGeoJsonSourceOptions Create() => new() { Size = (uint)sizeof(MlnGeoJsonSourceOptions) };
}
