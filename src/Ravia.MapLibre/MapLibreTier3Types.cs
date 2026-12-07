using System.Text.Json;
using Ravia.Maps;

namespace Ravia.MapLibre;

/// <summary>Process-wide or engine-scoped network availability status for MapLibre resource loading.</summary>
public enum MapNetworkStatus : byte
{
    /// <summary>MapLibre may issue network requests normally.</summary>
    Online = 1,

    /// <summary>MapLibre will not start network requests and serves only cached/offline resources.</summary>
    Offline = 2,
}

/// <summary>Maintenance operation executed on MapLibre's SQLite cache database.</summary>
public enum MapCacheDatabaseOperation : byte
{
    /// <summary>Deletes ambient cache entries while preserving downloaded offline regions.</summary>
    Clear = 1,

    /// <summary>Marks ambient cache entries stale so maps revalidate on next use; preserves offline regions.</summary>
    Invalidate = 2,

    /// <summary>Compacts the SQLite database file (<c>VACUUM</c>) to reclaim unused disk space.</summary>
    Pack = 3,

    /// <summary>Deletes the entire cache database including all offline regions and recreates an empty database.</summary>
    Reset = 4,
}

/// <summary>Reason why a MapLibre network or offline-region resource request failed.</summary>
public enum MapResourceErrorReason : byte
{
    /// <summary>Unclassified resource error.</summary>
    Other = 0,

    /// <summary>HTTP 404 or missing resource.</summary>
    NotFound = 1,

    /// <summary>Server-side 5xx or upstream error.</summary>
    Server = 2,

    /// <summary>Network connection or DNS failure.</summary>
    Connection = 3,

    /// <summary>HTTP 429 or upstream rate limit exceeded.</summary>
    RateLimit = 4,
}

/// <summary>Shape kind of a <see cref="MapOfflineRegionDefinition"/>.</summary>
public enum MapOfflineRegionDefinitionKind : byte
{
    /// <summary>Rectangular geographic bounds tile pyramid.</summary>
    TilePyramid = 1,

    /// <summary>Arbitrary GeoJSON geometry polygon/multipolygon.</summary>
    Geometry = 2,
}

/// <summary>Download state of an offline map region.</summary>
public enum MapOfflineRegionDownloadState : byte
{
    /// <summary>Region is idle / paused.</summary>
    Inactive = 0,

    /// <summary>Region is actively downloading or refreshing resources.</summary>
    Active = 1,
}

/// <summary>
/// Inline non-boxing offline region definition describing either a geographic bounding box
/// (<see cref="FromBounds"/>) or a GeoJSON geometry (<see cref="FromGeometry"/>) to cache offline.
/// </summary>
public readonly struct MapOfflineRegionDefinition : IEquatable<MapOfflineRegionDefinition>
{
    /// <summary>Shape discriminant (<see cref="MapOfflineRegionDefinitionKind.TilePyramid"/> or <see cref="MapOfflineRegionDefinitionKind.Geometry"/>).</summary>
    public MapOfflineRegionDefinitionKind Kind { get; }

    /// <summary>Style URL whose tiles, glyphs, and sprites this offline region caches.</summary>
    public string StyleUrl { get; }

    /// <summary>Geographic bounding box when <see cref="Kind"/> is <see cref="MapOfflineRegionDefinitionKind.TilePyramid"/>.</summary>
    public GeoBounds Bounds { get; }

    /// <summary>GeoJSON geometry JSON object when <see cref="Kind"/> is <see cref="MapOfflineRegionDefinitionKind.Geometry"/>.</summary>
    public string? GeometryJson { get; }

    /// <summary>Minimum zoom level included in the offline region.</summary>
    public double MinZoom { get; }

    /// <summary>Maximum zoom level included in the offline region (may be <see cref="double.PositiveInfinity"/> for all source zooms).</summary>
    public double MaxZoom { get; }

    /// <summary>Display pixel ratio of sprite/raster assets to download (e.g., <c>1</c> or <c>2</c>).</summary>
    public float PixelRatio { get; }

    /// <summary>When <c>true</c>, includes CJK ideograph glyph PBFs in the downloaded pack.</summary>
    public bool IncludeIdeographs { get; }

    private MapOfflineRegionDefinition(
        MapOfflineRegionDefinitionKind kind,
        string styleUrl,
        GeoBounds bounds,
        string? geometryJson,
        double minZoom,
        double maxZoom,
        float pixelRatio,
        bool includeIdeographs)
    {
        Kind = kind;
        StyleUrl = styleUrl;
        Bounds = bounds;
        GeometryJson = geometryJson;
        MinZoom = minZoom;
        MaxZoom = maxZoom;
        PixelRatio = pixelRatio;
        IncludeIdeographs = includeIdeographs;
    }

    /// <summary>Creates a rectangular tile-pyramid offline region definition.</summary>
    public static MapOfflineRegionDefinition FromBounds(
        string styleUrl,
        GeoBounds bounds,
        double minZoom = 0.0,
        double maxZoom = double.PositiveInfinity,
        float pixelRatio = 1f,
        bool includeIdeographs = false)
    {
        var def = new MapOfflineRegionDefinition(
            MapOfflineRegionDefinitionKind.TilePyramid,
            styleUrl,
            bounds,
            geometryJson: null,
            minZoom,
            maxZoom,
            pixelRatio,
            includeIdeographs);
        def.ValidateOrThrow(nameof(bounds));
        return def;
    }

    /// <summary>Creates a GeoJSON geometry-shaped offline region definition.</summary>
    public static MapOfflineRegionDefinition FromGeometry(
        string styleUrl,
        string geometryJson,
        double minZoom = 0.0,
        double maxZoom = double.PositiveInfinity,
        float pixelRatio = 1f,
        bool includeIdeographs = false)
    {
        var def = new MapOfflineRegionDefinition(
            MapOfflineRegionDefinitionKind.Geometry,
            styleUrl,
            default,
            geometryJson,
            minZoom,
            maxZoom,
            pixelRatio,
            includeIdeographs);
        def.ValidateOrThrow(nameof(geometryJson));
        return def;
    }

    internal static MapOfflineRegionDefinition FromNativeUnchecked(
        MapOfflineRegionDefinitionKind kind,
        string styleUrl,
        GeoBounds bounds,
        string? geometryJson,
        double minZoom,
        double maxZoom,
        float pixelRatio,
        bool includeIdeographs) =>
        new(kind, styleUrl, bounds, geometryJson, minZoom, maxZoom, pixelRatio, includeIdeographs);

    internal void ValidateOrThrow(string paramName)
    {
        if (Kind != MapOfflineRegionDefinitionKind.TilePyramid && Kind != MapOfflineRegionDefinitionKind.Geometry)
        {
            throw new ArgumentException("Offline region definition must be created via FromBounds or FromGeometry.", paramName);
        }

        if (string.IsNullOrWhiteSpace(StyleUrl))
        {
            throw new ArgumentException("Offline region StyleUrl must be non-empty.", paramName);
        }

        if (!double.IsFinite(MinZoom) || MinZoom < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, MinZoom, "MinZoom must be finite and >= 0.");
        }

        if (double.IsNaN(MaxZoom) || double.IsNegativeInfinity(MaxZoom) || MaxZoom < MinZoom)
        {
            throw new ArgumentOutOfRangeException(paramName, MaxZoom, "MaxZoom must be >= MinZoom (or +Infinity).");
        }

        if (!float.IsFinite(PixelRatio) || PixelRatio <= 0f)
        {
            throw new ArgumentOutOfRangeException(paramName, PixelRatio, "PixelRatio must be finite and > 0.");
        }

        if (Kind == MapOfflineRegionDefinitionKind.TilePyramid)
        {
            if (!Bounds.IsValid)
            {
                throw new ArgumentException("Offline region Bounds must be finite and valid.", paramName);
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(GeometryJson))
            {
                throw new ArgumentException("Offline geometry region requires non-empty GeoJSON geometry.", paramName);
            }

            using JsonDocument doc = JsonDocument.Parse(GeometryJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("Offline geometry region GeometryJson must be a JSON object.", paramName);
            }
        }
    }

    /// <inheritdoc />
    public bool Equals(MapOfflineRegionDefinition other) =>
        Kind == other.Kind &&
        string.Equals(StyleUrl, other.StyleUrl, StringComparison.Ordinal) &&
        Bounds.Equals(other.Bounds) &&
        string.Equals(GeometryJson, other.GeometryJson, StringComparison.Ordinal) &&
        BitConverter.DoubleToInt64Bits(MinZoom) == BitConverter.DoubleToInt64Bits(other.MinZoom) &&
        BitConverter.DoubleToInt64Bits(MaxZoom) == BitConverter.DoubleToInt64Bits(other.MaxZoom) &&
        BitConverter.SingleToInt32Bits(PixelRatio) == BitConverter.SingleToInt32Bits(other.PixelRatio) &&
        IncludeIdeographs == other.IncludeIdeographs;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is MapOfflineRegionDefinition other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(Kind, StyleUrl, Bounds, GeometryJson, MinZoom, MaxZoom, PixelRatio, IncludeIdeographs);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(MapOfflineRegionDefinition left, MapOfflineRegionDefinition right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(MapOfflineRegionDefinition left, MapOfflineRegionDefinition right) => !left.Equals(right);
}

/// <summary>Stored offline region metadata and definition returned by offline region queries.</summary>
public readonly record struct MapOfflineRegionInfo(
    long Id,
    MapOfflineRegionDefinition Definition,
    byte[] Metadata);

/// <summary>Download progress snapshot for an offline region.</summary>
public readonly record struct MapOfflineRegionStatus(
    MapOfflineRegionDownloadState DownloadState,
    ulong CompletedResourceCount,
    ulong CompletedResourceSize,
    ulong CompletedTileCount,
    ulong RequiredTileCount,
    ulong CompletedTileSize,
    ulong RequiredResourceCount,
    bool RequiredResourceCountIsPrecise,
    bool IsComplete);

/// <summary>Expiration and staleness summary for resources stored in an offline region.</summary>
public readonly record struct MapOfflineRegionExpiry(
    DateTimeOffset? StaleAfter,
    DateTimeOffset? UsableOfflineUntil,
    ulong StaleResourceCount,
    ulong UnusableResourceCount);

/// <summary>UI-thread event payload raised when an observed offline region's download progress updates.</summary>
public readonly record struct MapOfflineRegionStatusEvent(
    long RegionId,
    MapOfflineRegionStatus Status);

/// <summary>UI-thread event payload raised when an observed offline region resource download fails.</summary>
public readonly record struct MapOfflineRegionErrorEvent(
    long RegionId,
    MapResourceErrorReason Reason,
    string Message);

/// <summary>Kinetic pan fling / inertia tuning options for <see cref="MapLibreView"/>.</summary>
public readonly record struct MapInertiaOptions(
    float Deceleration = 2500f,
    float MaxSpeed = 1400f,
    float MinSpeed = 120f,
    float Linearity = 0.3f,
    int MaxDurationMs = 800)
{
    /// <summary>Default MapLibre GL JS-aligned inertia physics parameters.</summary>
    public static readonly MapInertiaOptions Default = new();

    internal MapInertiaOptions Sanitized()
    {
        float decel = float.IsFinite(Deceleration) && Deceleration > 10f ? Deceleration : 2500f;
        float maxSpeed = float.IsFinite(MaxSpeed) && MaxSpeed > 10f ? MaxSpeed : 1400f;
        float minSpeed = float.IsFinite(MinSpeed) && MinSpeed >= 0f ? MathF.Min(MinSpeed, maxSpeed) : 120f;
        float linearity = float.IsFinite(Linearity) && Linearity > 0.05f ? Math.Clamp(Linearity, 0.05f, 1.0f) : 0.3f;
        int maxDur = Math.Clamp(MaxDurationMs > 0 ? MaxDurationMs : 800, 120, 3000);
        return new MapInertiaOptions(decel, maxSpeed, minSpeed, linearity, maxDur);
    }
}

/// <summary>Elevation pixel encoding used by a <c>raster-dem</c> tile source.</summary>
public enum MapRasterDemEncoding : byte
{
    /// <summary>Mapbox Terrain-RGB encoding (<c>"mapbox"</c>).</summary>
    Mapbox = 0,

    /// <summary>Mapzen Terrarium RGB encoding (<c>"terrarium"</c>).</summary>
    Terrarium = 1,
}

/// <summary>Declarative specification for adding a 3D <c>raster-dem</c> elevation source.</summary>
public readonly record struct MapRasterDemSourceSpec(
    string Id,
    string? Url = null,
    string[]? Tiles = null,
    MapRasterDemEncoding Encoding = MapRasterDemEncoding.Terrarium,
    int TileSize = 256,
    double MinZoom = 0.0,
    double MaxZoom = 22.0,
    string? Attribution = null)
{
    internal void ValidateOrThrow(string paramName)
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ArgumentException("Raster-DEM source Id must be non-empty.", paramName);
        }

        bool hasUrl = !string.IsNullOrWhiteSpace(Url);
        bool hasTiles = Tiles is { Length: > 0 };
        if (!hasUrl && !hasTiles)
        {
            throw new ArgumentException("Raster-DEM source requires either Url or at least one tile template in Tiles.", paramName);
        }

        if (TileSize <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, TileSize, "TileSize must be > 0.");
        }

        if (!double.IsFinite(MinZoom) || MinZoom < 0.0 || !double.IsFinite(MaxZoom) || MaxZoom < MinZoom)
        {
            throw new ArgumentOutOfRangeException(paramName, "MinZoom and MaxZoom must be finite with 0 <= MinZoom <= MaxZoom.");
        }
    }
}

/// <summary>Terrain tile skirt policy configured at map creation via <see cref="MapLibreOptions"/>.</summary>
public enum MapTerrainSkirtLength : byte
{
    /// <summary>Automatically extend tile skirts to conceal inter-tile cracks.</summary>
    Auto = 0,

    /// <summary>Disable tile skirts so translucent overlays do not reveal skirt geometry.</summary>
    None = 1,
}

/// <summary>3D DEM terrain root-property specification (<c>"terrain"</c>).</summary>
public readonly record struct MapTerrainSpec(
    string SourceId,
    double Exaggeration = 1.0)
{
    internal void ValidateOrThrow(string paramName)
    {
        if (string.IsNullOrWhiteSpace(SourceId))
        {
            throw new ArgumentException("Terrain SourceId must be non-empty.", paramName);
        }

        if (!double.IsFinite(Exaggeration) || Exaggeration < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, Exaggeration, "Terrain Exaggeration must be finite and >= 0.");
        }
    }
}

/// <summary>Style root <c>"sky"</c> atmosphere/fog specification (typed fields or raw JSON override).</summary>
public readonly record struct MapSkySpec(
    string? SkyColor = null,
    string? HorizonColor = null,
    string? FogColor = null,
    double? SkyHorizonBlend = null,
    double? HorizonFogBlend = null,
    double? FogGroundBlend = null,
    double? AtmosphereBlend = null,
    string? RawJson = null);

/// <summary>Style root <c>"light"</c> directional lighting specification (typed fields or raw JSON override).</summary>
public readonly record struct MapLightSpec(
    string? Anchor = null,
    string? Color = null,
    double? Intensity = null,
    double? PositionRadial = null,
    double? PositionAzimuthal = null,
    double? PositionPolar = null,
    string? RawJson = null);

/// <summary>
/// Request parameters for exporting a static map snapshot via <see cref="MapLibreController.RequestStillImageAsync"/>
/// (<c>MLN_MAP_MODE_STATIC</c>, applying <c>Style + Camera + Padding + Projection</c>).
/// Omitted/zero fields inherit the controller's active settled viewport, DPI scale, rendered camera, padding, and style.
/// </summary>
public readonly record struct MapStillImageRequest(
    uint Width = 0,
    uint Height = 0,
    float ScaleFactor = 0f,
    MapCameraState? Camera = null,
    MapEdgeInsets? Padding = null,
    string? StyleUrl = null,
    string? StyleJson = null)
{
    /// <summary>Maximum allowed logical dimension for static snapshots.</summary>
    public const uint MaxDimension = 4096u;

    /// <summary>Minimum allowed scale factor for static snapshots.</summary>
    public const float MinScaleFactor = 0.25f;

    /// <summary>Maximum allowed scale factor for static snapshots.</summary>
    public const float MaxScaleFactor = 4.0f;

    internal void ValidateResolvedOrThrow(string paramName)
    {
        if (Width == 0 || Width > MaxDimension)
        {
            throw new ArgumentOutOfRangeException(paramName, Width, $"Still image Width must be in 1..{MaxDimension}.");
        }

        if (Height == 0 || Height > MaxDimension)
        {
            throw new ArgumentOutOfRangeException(paramName, Height, $"Still image Height must be in 1..{MaxDimension}.");
        }

        if (!float.IsFinite(ScaleFactor) || ScaleFactor < MinScaleFactor || ScaleFactor > MaxScaleFactor)
        {
            throw new ArgumentOutOfRangeException(paramName, ScaleFactor, $"Still image ScaleFactor must be in {MinScaleFactor}..{MaxScaleFactor}.");
        }

        if (Padding is MapEdgeInsets p)
        {
            p.ValidateOrThrow(nameof(Padding));
        }

        if (string.IsNullOrWhiteSpace(StyleJson) && string.IsNullOrWhiteSpace(StyleUrl))
        {
            throw new InvalidOperationException("RequestStillImageAsync requires an active style on the controller or an explicit StyleUrl/StyleJson in MapStillImageRequest.");
        }
    }
}

/// <summary>Anchor placement mode for declarative <see cref="MapPopup"/> callouts.</summary>
public enum MapPopupAnchor : byte
{
    /// <summary>Prefer placing the popup above the target coordinate, automatically flipping below when near the top edge.</summary>
    Auto = 0,

    /// <summary>Pin the popup's bottom edge above the coordinate.</summary>
    Bottom = 1,

    /// <summary>Pin the popup's top edge below the coordinate.</summary>
    Top = 2,

    /// <summary>Pin the popup's left edge to the right of the coordinate.</summary>
    Left = 3,

    /// <summary>Pin the popup's right edge to the left of the coordinate.</summary>
    Right = 4,
}
