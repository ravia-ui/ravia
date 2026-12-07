using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>Map projection mode for <see cref="MapLibreView"/>.</summary>
public enum MapProjectionKind : byte
{
    /// <summary>Standard Web Mercator flat/tilted 2.5D projection.</summary>
    Mercator = 0,

    /// <summary>Spherical 3D globe projection with far-hemisphere marker occlusion.</summary>
    Globe = 1,
}

/// <summary>Supported MapLibre style layer kinds for <see cref="MapLayerSpec"/>.</summary>
public enum MapLayerKind : byte
{
    /// <summary>Filled polygon layer (<c>"fill"</c>).</summary>
    Fill = 0,

    /// <summary>Stroked line/route layer (<c>"line"</c>).</summary>
    Line = 1,

    /// <summary>Point circle marker layer (<c>"circle"</c>).</summary>
    Circle = 2,

    /// <summary>Text/icon symbol layer (<c>"symbol"</c>).</summary>
    Symbol = 3,

    /// <summary>Raster tile layer (<c>"raster"</c>).</summary>
    Raster = 4,

    /// <summary>3D extruded polygon layer (<c>"fill-extrusion"</c>).</summary>
    FillExtrusion = 5,

    /// <summary>Solid background layer (<c>"background"</c>).</summary>
    Background = 6,

    /// <summary>Density heatmap layer (<c>"heatmap"</c>).</summary>
    Heatmap = 7,

    /// <summary>Terrain hillshade layer (<c>"hillshade"</c>).</summary>
    Hillshade = 8,
}

/// <summary>Immutable MapLibre camera state value type (0 B steady-state GC, zero boxing).</summary>
public readonly record struct MapCameraState(
    GeoPoint Center,
    double Zoom,
    double Pitch = 0.0,
    double Bearing = 0.0,
    MapProjectionKind Projection = MapProjectionKind.Mercator)
{
    /// <summary>Minimum supported zoom level.</summary>
    public const double MinZoom = 0.0;

    /// <summary>Maximum supported zoom level.</summary>
    public const double MaxZoom = 22.0;

    /// <summary>Maximum interactive 3D pitch angle in degrees.</summary>
    public const double MaxPitchDegrees = 60.0;

    /// <summary>Default camera centered at <c>(0°, 0°)</c>, zoom <c>2.0</c>.</summary>
    public static readonly MapCameraState Default = new(GeoPoint.Zero, 2.0, 0.0, 0.0, MapProjectionKind.Mercator);

    /// <summary>Returns this camera state clamped to valid latitude, longitude, zoom, pitch, and bearing ranges.</summary>
    public MapCameraState Normalized() =>
        new(
            Center.IsFinite ? Center.Normalized() : GeoPoint.Zero,
            ClampZoom(Zoom),
            ClampPitch(Pitch),
            NormalizeBearing(Bearing),
            Projection);

    /// <summary>Clamps <paramref name="zoom"/> to <c>[0, 22]</c>.</summary>
    public static double ClampZoom(double zoom) =>
        double.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : 2.0;

    /// <summary>Clamps <paramref name="pitch"/> to <c>[0, 60]</c> degrees.</summary>
    public static double ClampPitch(double pitch) =>
        double.IsFinite(pitch) ? Math.Clamp(pitch, 0.0, MaxPitchDegrees) : 0.0;

    /// <summary>Normalizes <paramref name="bearing"/> into <c>[-180, 180)</c> degrees.</summary>
    public static double NormalizeBearing(double bearing)
    {
        if (!double.IsFinite(bearing))
        {
            return 0.0;
        }

        double wrapped = (bearing + 180.0) % 360.0;
        if (wrapped < 0.0)
        {
            wrapped += 360.0;
        }

        return wrapped - 180.0;
    }

    /// <summary>True when two camera states differ beyond floating-point noise.</summary>
    public bool DiffersFrom(in MapCameraState other) =>
        Projection != other.Projection ||
        Math.Abs(Center.Latitude - other.Center.Latitude) > 1e-7 ||
        Math.Abs(Center.Longitude - other.Center.Longitude) > 1e-7 ||
        Math.Abs(Zoom - other.Zoom) > 1e-5 ||
        Math.Abs(Pitch - other.Pitch) > 1e-4 ||
        Math.Abs(Bearing - other.Bearing) > 1e-4;
}

/// <summary>Live GPS position fix with optional compass heading and horizontal accuracy radius.</summary>
public readonly record struct MapLocationFix(
    GeoPoint Position,
    double? HeadingDegrees = null,
    double? AccuracyMeters = null);

/// <summary>Declarative MapLibre style layer specification for runtime overlay layers.</summary>
public readonly record struct MapLayerSpec(
    string Id,
    MapLayerKind Kind,
    string SourceId,
    string PaintJson = "{}",
    string? LayoutJson = null,
    string? SourceLayer = null,
    string? FilterJson = null,
    string? BeforeLayerId = null);

/// <summary>Declarative MapLibre vector tile source specification (TileJSON URL or explicit tile templates).</summary>
public readonly record struct MapVectorSourceSpec(
    string Id,
    string? Url = null,
    string[]? Tiles = null,
    double MinZoom = 0.0,
    double MaxZoom = 22.0);

/// <summary>Rendered map feature returned by <see cref="MapLibreController.QueryRenderedFeaturesAsync(float, float, IReadOnlyList{string}?, CancellationToken)"/>.</summary>
public readonly record struct MapRenderedFeature(
    string LayerId,
    string SourceId,
    string? SourceLayer,
    string FeatureGeoJson,
    string PropertiesJson);

/// <summary>Click/tap event payload delivered by <see cref="MapLibreView.OnMapClick"/>.</summary>
public readonly record struct MapLibreTapEvent(
    GeoPoint Coordinate,
    float ScreenX,
    float ScreenY);

/// <summary>Runtime configuration options for native <c>maplibre-native-c</c> initialization.</summary>
public sealed record MapLibreOptions
{
    /// <summary>Default in-memory options with automatic Apple Metal zero-copy <c>IOSurface</c> transport.</summary>
    public static readonly MapLibreOptions Default = new();

    /// <summary>Optional SQLite tile cache file path; empty/null uses an in-memory cache (recommended for tests).</summary>
    public string? CachePath { get; init; }

    /// <summary>Optional local asset root directory for <c>asset://</c> style URLs.</summary>
    public string? AssetPath { get; init; }

    /// <summary>Optional HTTP User-Agent string for remote style/tile requests.</summary>
    public string? UserAgent { get; init; }

    /// <summary>
    /// Forces offscreen CPU readback + <c>UploadRgba8</c> instead of Apple <c>ExportedRing</c>
    /// <c>IOSurface</c> zero-copy import (useful for diagnostics and cross-platform parity tests).
    /// </summary>
    public bool ForceOffscreenCpuReadback { get; init; }

    /// <summary>
    /// When <c>true</c>, keeps unpacked parsed vector tiles and their GPU buffers resident in RAM
    /// after they leave the viewport. Defaults to <c>false</c> to bound resident memory during
    /// extended panning and zooming (re-reading compressed tiles from the SQLite ambient cache instead).
    /// </summary>
    public bool TileCacheEnabled { get; init; }

    /// <summary>
    /// Number of parent zoom levels MapLibre prefetches beneath the active zoom (<c>0..4</c>).
    /// Defaults to <c>1</c> to balance smooth zooming with bounded native tile memory.
    /// </summary>
    public uint PrefetchZoomDelta { get; init; } = 1;

    /// <summary>
    /// Maximum byte size of MapLibre's SQLite ambient tile cache (defaults to <c>16 MiB</c>).
    /// </summary>
    public ulong MaxAmbientCacheBytes { get; init; } = 16UL * 1024UL * 1024UL;

    /// <summary>
    /// When <c>true</c> (default), automatically trims rebuildable MapLibre renderer caches and
    /// releases freed native malloc pages once the map settles to idle after camera navigation.
    /// </summary>
    public bool AutoReduceMemoryOnIdle { get; init; } = true;

    /// <summary>
    /// Optional declarative HTTP header rules applied natively immediately after runtime creation
    /// (before the initial <c>style.json</c> fetch). Cannot be combined with <see cref="HttpHeaderTransform"/>.
    /// </summary>
    public IReadOnlyList<MapHttpHeaderRule>? HttpHeaderRules { get; init; }

    /// <summary>
    /// Optional dynamic HTTP header callback applied immediately after runtime creation.
    /// Cannot be combined with <see cref="HttpHeaderRules"/>.
    /// </summary>
    public MapHttpHeaderTransformCallback? HttpHeaderTransform { get; init; }

    /// <summary>
    /// Optional declarative URL query-parameter rules applied natively immediately after runtime creation
    /// (before the initial <c>style.json</c> fetch). Cannot be combined with <see cref="UrlTransform"/>.
    /// </summary>
    public IReadOnlyList<MapUrlQueryRule>? UrlQueryRules { get; init; }

    /// <summary>
    /// Optional dynamic URL rewrite callback applied immediately after runtime creation.
    /// Cannot be combined with <see cref="UrlQueryRules"/>.
    /// </summary>
    public MapUrlTransformCallback? UrlTransform { get; init; }

    /// <summary>
    /// Optional 3D terrain tile skirt policy passed to <c>mln_map_options.terrain_skirt_length</c>.
    /// </summary>
    public MapTerrainSkirtLength? TerrainSkirtLength { get; init; }

    /// <summary>
    /// Optional maximum GPU memory in bytes for layers draped over 3D terrain
    /// (<c>mln_map_options.terrain_drape_memory_limit</c>).
    /// </summary>
    public ulong? TerrainDrapeMemoryLimitBytes { get; init; }
}

/// <summary>Curated style URLs and attribution presets for <see cref="MapLibreView"/>.</summary>
public static class MapLibreStylePresets
{
    /// <summary>Spotgide live vector style (102 vector layers, 19 curved SDF symbol layers, OpenMapTiles + shaded relief).</summary>
    public const string SpotgideStyleUrl = "https://maps.spotgide.com/styles/Spotgide/style.json";

    /// <summary>Default attribution text for the Spotgide vector style.</summary>
    public const string SpotgideAttribution = "© OpenMapTiles · © OpenStreetMap contributors · Spotgide";
}
