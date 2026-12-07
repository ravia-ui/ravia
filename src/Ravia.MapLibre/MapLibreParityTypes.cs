using System.Globalization;
using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>Origin of a MapLibre camera movement lifecycle event.</summary>
public enum MapCameraChangeOrigin : byte
{
    /// <summary>Initiated programmatically via controller methods (<c>JumpTo</c>, <c>EaseTo</c>, <c>FlyTo</c>, <c>FitBounds</c>, <c>SetBounds</c>, navigation buttons).</summary>
    Programmatic = 0,

    /// <summary>Initiated directly by user pointer/touch/wheel interaction on <see cref="MapLibreView"/>.</summary>
    UserGesture = 1,
}

/// <summary>Value-type camera lifecycle event payload (0 B steady-state GC, zero boxing).</summary>
public readonly record struct MapLibreCameraEvent(
    MapCameraState Camera,
    MapCameraChangeOrigin Origin);

/// <summary>Value-type pointer/gesture event payload delivered by <see cref="MapLibreView"/> (0 B steady-state GC, zero boxing).</summary>
public readonly record struct MapLibrePointerEvent(
    GeoPoint Coordinate,
    float ScreenX,
    float ScreenY,
    KeyModifiers Modifiers = KeyModifiers.None);

/// <summary>Value-type viewport resize event payload delivered after layout settles (0 B steady-state GC, zero boxing).</summary>
public readonly record struct MapLibreResizeEvent(
    float Width,
    float Height,
    float DpiScale);

/// <summary>
/// Partial-update camera bounds and zoom/pitch constraints passed to <see cref="MapLibreController.SetBounds"/>.
/// Unset (<c>null</c>) properties retain their existing constraint values.
/// </summary>
public readonly record struct MapCameraBoundsOptions
{
    /// <summary>Optional geographic bounding box constraining the camera center.</summary>
    public GeoBounds? MaxBounds { get; init; }

    /// <summary>When <c>true</c>, removes any active <see cref="MaxBounds"/> restriction (cannot be combined with <see cref="MaxBounds"/>).</summary>
    public bool ClearMaxBounds { get; init; }

    /// <summary>Optional minimum zoom level (<c>0..22</c>).</summary>
    public double? MinZoom { get; init; }

    /// <summary>Optional maximum zoom level (<c>0..22</c>).</summary>
    public double? MaxZoom { get; init; }

    /// <summary>Optional minimum 3D pitch angle in degrees (<c>0..60</c>).</summary>
    public double? MinPitch { get; init; }

    /// <summary>Optional maximum 3D pitch angle in degrees (<c>0..60</c>).</summary>
    public double? MaxPitch { get; init; }

    /// <summary>True when no constraint fields or clear flags are specified.</summary>
    public bool IsEmpty =>
        !MaxBounds.HasValue &&
        !ClearMaxBounds &&
        !MinZoom.HasValue &&
        !MaxZoom.HasValue &&
        !MinPitch.HasValue &&
        !MaxPitch.HasValue;
}

/// <summary>Kind of a MapLibre style source returned by <see cref="MapLibreController.ListSourcesAsync"/>.</summary>
public enum MapStyleSourceKind : byte
{
    /// <summary>Unknown or custom plugin source kind.</summary>
    Unknown = 0,

    /// <summary>Vector tile source (<c>"vector"</c>).</summary>
    Vector = 1,

    /// <summary>Raster tile source (<c>"raster"</c>).</summary>
    Raster = 2,

    /// <summary>Raster DEM elevation source (<c>"raster-dem"</c>).</summary>
    RasterDem = 3,

    /// <summary>GeoJSON source (<c>"geojson"</c>).</summary>
    GeoJson = 4,

    /// <summary>Geo-referenced image source (<c>"image"</c>).</summary>
    Image = 5,

    /// <summary>Geo-referenced video source (<c>"video"</c>).</summary>
    Video = 6,
}

/// <summary>Read-only metadata snapshot for a layer in the active MapLibre style.</summary>
public readonly record struct MapStyleLayerInfo(
    string Id,
    string Type,
    string SourceId,
    string SourceLayer,
    double MinZoom,
    double MaxZoom,
    bool Visible);

/// <summary>Read-only metadata snapshot for a source in the active MapLibre style.</summary>
public readonly record struct MapStyleSourceInfo(
    string Id,
    MapStyleSourceKind Kind,
    bool IsVolatile,
    string Attribution,
    string Url);

/// <summary>Discriminator for a non-boxing <see cref="MapFeatureId"/>.</summary>
public enum MapFeatureIdKind : byte
{
    /// <summary>Uninitialized / empty feature ID.</summary>
    None = 0,

    /// <summary>UTF-8 string feature ID.</summary>
    String = 1,

    /// <summary>Unsigned 64-bit integer feature ID.</summary>
    UInt64 = 2,

    /// <summary>Signed 64-bit integer feature ID.</summary>
    Int64 = 3,

    /// <summary>Finite IEEE-754 double feature ID.</summary>
    Double = 4,
}

/// <summary>
/// Non-boxing tagged value struct representing a MapLibre feature identifier (<c>string</c>,
/// <c>ulong</c>, <c>long</c>, or finite <c>double</c>). Uses structural equality by
/// <see cref="Kind"/> + value (normalizing <c>-0.0</c> to <c>0.0</c>) and provides
/// <see cref="ToCanonicalKey"/> matching MapLibre's text comparison rules (<c>7</c>, <c>7.0</c>, and <c>"7"</c>).
/// </summary>
public readonly struct MapFeatureId : IEquatable<MapFeatureId>
{
    /// <summary>Active value kind stored in this identifier.</summary>
    public MapFeatureIdKind Kind { get; }

    /// <summary>String identifier when <see cref="Kind"/> is <see cref="MapFeatureIdKind.String"/>.</summary>
    public string? StringValue { get; }

    /// <summary>Unsigned 64-bit identifier when <see cref="Kind"/> is <see cref="MapFeatureIdKind.UInt64"/>.</summary>
    public ulong UInt64Value { get; }

    /// <summary>Signed 64-bit identifier when <see cref="Kind"/> is <see cref="MapFeatureIdKind.Int64"/>.</summary>
    public long Int64Value { get; }

    /// <summary>Finite double identifier when <see cref="Kind"/> is <see cref="MapFeatureIdKind.Double"/>.</summary>
    public double DoubleValue { get; }

    /// <summary>True when this identifier holds a valid non-empty value.</summary>
    public bool IsValid =>
        Kind switch
        {
            MapFeatureIdKind.String => !string.IsNullOrEmpty(StringValue),
            MapFeatureIdKind.UInt64 => true,
            MapFeatureIdKind.Int64 => true,
            MapFeatureIdKind.Double => double.IsFinite(DoubleValue),
            _ => false,
        };

    private MapFeatureId(MapFeatureIdKind kind, string? stringValue, ulong uint64Value, long int64Value, double doubleValue)
    {
        Kind = kind;
        StringValue = stringValue;
        UInt64Value = uint64Value;
        Int64Value = int64Value;
        DoubleValue = doubleValue;
    }

    /// <summary>Creates a string <see cref="MapFeatureId"/>.</summary>
    public static MapFeatureId FromString(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        return new MapFeatureId(MapFeatureIdKind.String, value, 0UL, 0L, 0.0);
    }

    /// <summary>Creates an unsigned 64-bit integer <see cref="MapFeatureId"/>.</summary>
    public static MapFeatureId FromUInt64(ulong value) =>
        new(MapFeatureIdKind.UInt64, null, value, 0L, 0.0);

    /// <summary>Creates a signed 64-bit integer <see cref="MapFeatureId"/>.</summary>
    public static MapFeatureId FromInt64(long value) =>
        new(MapFeatureIdKind.Int64, null, 0UL, value, 0.0);

    /// <summary>Creates a finite <see cref="double"/> <see cref="MapFeatureId"/> (normalizing <c>-0.0</c> to <c>0.0</c>).</summary>
    public static MapFeatureId FromDouble(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Feature ID double value must be finite.");
        }

        double normalized = value == 0.0 ? 0.0 : value;
        return new MapFeatureId(MapFeatureIdKind.Double, null, 0UL, 0L, normalized);
    }

    /// <summary>Implicitly converts a string to a <see cref="MapFeatureId"/>.</summary>
    public static implicit operator MapFeatureId(string value) => FromString(value);

    /// <summary>Implicitly converts a <see cref="long"/> to a <see cref="MapFeatureId"/>.</summary>
    public static implicit operator MapFeatureId(long value) => FromInt64(value);

    /// <summary>Implicitly converts an <see cref="int"/> to a <see cref="MapFeatureId"/>.</summary>
    public static implicit operator MapFeatureId(int value) => FromInt64(value);

    /// <summary>Implicitly converts a <see cref="ulong"/> to a <see cref="MapFeatureId"/>.</summary>
    public static implicit operator MapFeatureId(ulong value) => FromUInt64(value);

    /// <summary>Implicitly converts a finite <see cref="double"/> to a <see cref="MapFeatureId"/>.</summary>
    public static implicit operator MapFeatureId(double value) => FromDouble(value);

    /// <summary>
    /// Formats this feature ID as the canonical text key MapLibre uses for comparison
    /// (shortest decimal form for numbers so <c>7</c>, <c>7.0</c>, and <c>"7"</c> match).
    /// </summary>
    public string ToCanonicalKey() =>
        Kind switch
        {
            MapFeatureIdKind.String => StringValue ?? string.Empty,
            MapFeatureIdKind.UInt64 => UInt64Value.ToString(CultureInfo.InvariantCulture),
            MapFeatureIdKind.Int64 => Int64Value.ToString(CultureInfo.InvariantCulture),
            MapFeatureIdKind.Double => (DoubleValue == 0.0 ? 0.0 : DoubleValue).ToString("G17", CultureInfo.InvariantCulture),
            _ => string.Empty,
        };

    /// <inheritdoc />
    public bool Equals(MapFeatureId other) =>
        Kind == other.Kind &&
        Kind switch
        {
            MapFeatureIdKind.None => true,
            MapFeatureIdKind.String => string.Equals(StringValue, other.StringValue, StringComparison.Ordinal),
            MapFeatureIdKind.UInt64 => UInt64Value == other.UInt64Value,
            MapFeatureIdKind.Int64 => Int64Value == other.Int64Value,
            MapFeatureIdKind.Double => BitConverter.DoubleToInt64Bits(DoubleValue == 0.0 ? 0.0 : DoubleValue) ==
                                       BitConverter.DoubleToInt64Bits(other.DoubleValue == 0.0 ? 0.0 : other.DoubleValue),
            _ => false,
        };

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MapFeatureId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        Kind switch
        {
            MapFeatureIdKind.String => HashCode.Combine(Kind, StringComparer.Ordinal.GetHashCode(StringValue ?? string.Empty)),
            MapFeatureIdKind.UInt64 => HashCode.Combine(Kind, UInt64Value),
            MapFeatureIdKind.Int64 => HashCode.Combine(Kind, Int64Value),
            MapFeatureIdKind.Double => HashCode.Combine(Kind, BitConverter.DoubleToInt64Bits(DoubleValue == 0.0 ? 0.0 : DoubleValue)),
            _ => 0,
        };

    /// <summary>Equality operator.</summary>
    public static bool operator ==(MapFeatureId left, MapFeatureId right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(MapFeatureId left, MapFeatureId right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => ToCanonicalKey();
}

/// <summary>Identifies a feature or source layer for MapLibre feature-state operations.</summary>
public readonly record struct MapFeatureTarget(
    string SourceId,
    MapFeatureId? FeatureId = null,
    string? SourceLayer = null);

/// <summary>
/// Zero-allocation internal view event sink bridging <see cref="MapLibreController"/> lifecycle and
/// camera events directly to the currently attached <see cref="MapLibreView"/> without per-event
/// delegate allocations on mount.
/// </summary>
internal interface IMapLibreViewEventSink
{
    void OnControllerLoaded();
    void OnControllerStyleLoaded();
    void OnControllerMapIdle();
    void OnControllerError(string message);
    void OnControllerResized(in MapLibreResizeEvent ev);
    void OnControllerMoveStarted(in MapLibreCameraEvent ev);
    void OnControllerMoved(in MapLibreCameraEvent ev);
    void OnControllerMoveEnded(in MapLibreCameraEvent ev);
    void OnControllerZoomStarted(in MapLibreCameraEvent ev);
    void OnControllerZoomed(in MapLibreCameraEvent ev);
    void OnControllerZoomEnded(in MapLibreCameraEvent ev);
    void OnControllerRotateStarted(in MapLibreCameraEvent ev);
    void OnControllerRotated(in MapLibreCameraEvent ev);
    void OnControllerRotateEnded(in MapLibreCameraEvent ev);
    void OnControllerPitchStarted(in MapLibreCameraEvent ev);
    void OnControllerPitched(in MapLibreCameraEvent ev);
    void OnControllerPitchEnded(in MapLibreCameraEvent ev);
    void OnControllerStyleImageMissing(string imageId);
    void OnControllerSourceData(in MapSourceDataEvent ev);
    void OnControllerOfflineRegionStatusChanged(in MapOfflineRegionStatusEvent ev);
    void OnControllerOfflineRegionError(in MapOfflineRegionErrorEvent ev);
}
