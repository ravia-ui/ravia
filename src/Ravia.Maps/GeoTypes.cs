namespace Ravia.Maps;

/// <summary>Mouse-wheel zoom interaction mode for <see cref="MapView"/>.</summary>
public enum WheelZoomMode : byte
{
    /// <summary>Bare mouse-wheel or trackpad scroll over the map zooms around the pointer and prevents outer scrollables from scrolling (default).</summary>
    Always = 0,

    /// <summary>Zoom only when <c>Ctrl</c> or <c>Cmd/Meta</c> is held; unmodified wheel events bubble cleanly to enclosing <c>&lt;ScrollView&gt;</c>s.</summary>
    CtrlOrMetaOnly = 1,

    /// <summary>Ignore wheel events on the map and always bubble them to enclosing <c>&lt;ScrollView&gt;</c>s.</summary>
    Disabled = 2,
}

/// <summary>WGS-84 geographic coordinate pair (degrees latitude and longitude, non-boxing value type).</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    /// <summary>Origin coordinate at <c>(0°, 0°)</c>.</summary>
    public static readonly GeoPoint Zero = new(0.0, 0.0);

    /// <summary>True when both <see cref="Latitude"/> and <see cref="Longitude"/> are finite numbers.</summary>
    public bool IsFinite => double.IsFinite(Latitude) && double.IsFinite(Longitude);

    /// <summary>Returns this point clamped to Web Mercator latitude bounds and wrapped to <c>[-180, 180)</c> longitude.</summary>
    public GeoPoint Normalized() =>
        new(WebMercatorProjection.ClampLatitude(Latitude), WebMercatorProjection.NormalizeLongitude(Longitude));
}

/// <summary>Axis-aligned geographic bounding box in WGS-84 degrees.</summary>
public readonly record struct GeoBounds(double MinLatitude, double MinLongitude, double MaxLatitude, double MaxLongitude)
{
    /// <summary>True when all four bounds are finite and <see cref="MinLatitude"/> &lt;= <see cref="MaxLatitude"/>.</summary>
    public bool IsValid =>
        double.IsFinite(MinLatitude) &&
        double.IsFinite(MinLongitude) &&
        double.IsFinite(MaxLatitude) &&
        double.IsFinite(MaxLongitude) &&
        MinLatitude <= MaxLatitude;

    /// <summary>True when this bounding box spans eastward across the <c>±180°</c> antimeridian (<see cref="MinLongitude"/> &gt; <see cref="MaxLongitude"/>).</summary>
    public bool CrossesAntimeridian => IsValid && MinLongitude > MaxLongitude;

    /// <summary>Geographic midpoint of this bounding box (antimeridian-aware when <see cref="CrossesAntimeridian"/> is <c>true</c>).</summary>
    public GeoPoint Center
    {
        get
        {
            double midLat = (MinLatitude + MaxLatitude) * 0.5;
            double midLon = MinLongitude <= MaxLongitude
                ? (MinLongitude + MaxLongitude) * 0.5
                : WebMercatorProjection.NormalizeLongitude((MinLongitude + (MaxLongitude + 360.0)) * 0.5);
            return new GeoPoint(midLat, midLon);
        }
    }

    /// <summary>Computes the tightest antimeridian-aware bounding box enclosing <paramref name="points"/>.</summary>
    public static bool TryFromPoints(ReadOnlySpan<GeoPoint> points, out GeoBounds bounds)
    {
        GeoBounds acc = default;
        bool any = false;

        for (int i = 0; i < points.Length; i++)
        {
            GeoPoint pt = points[i];
            if (!pt.IsFinite)
            {
                continue;
            }

            if (!any)
            {
                GeoPoint n = pt.Normalized();
                acc = new GeoBounds(n.Latitude, n.Longitude, n.Latitude, n.Longitude);
                any = true;
            }
            else
            {
                acc = acc.Include(pt);
            }
        }

        if (!any)
        {
            bounds = default;
            return false;
        }

        bounds = acc;
        return true;
    }

    /// <summary>Returns a new <see cref="GeoBounds"/> expanded along the shortest longitudinal arc to include <paramref name="point"/>.</summary>
    public GeoBounds Include(GeoPoint point)
    {
        if (!point.IsFinite)
        {
            return this;
        }

        double lat = WebMercatorProjection.ClampLatitude(point.Latitude);
        double lon = WebMercatorProjection.NormalizeLongitude(point.Longitude);
        if (!IsValid)
        {
            return new GeoBounds(lat, lon, lat, lon);
        }

        double minLat = Math.Min(MinLatitude, lat);
        double maxLat = Math.Max(MaxLatitude, lat);

        // Full-world longitudinal span already encloses every longitude.
        if (MinLongitude <= -180.0 && MaxLongitude >= 180.0)
        {
            return new GeoBounds(minLat, -180.0, maxLat, 180.0);
        }

        double west = WebMercatorProjection.NormalizeLongitude(MinLongitude);
        double east = MaxLongitude == 180.0 ? 180.0 : WebMercatorProjection.NormalizeLongitude(MaxLongitude);
        double span = west <= east ? (east - west) : ((east + 360.0) - west);

        double distFromWest = (lon - west) % 360.0;
        if (distFromWest < 0.0)
        {
            distFromWest += 360.0;
        }

        if (distFromWest <= span)
        {
            return new GeoBounds(minLat, MinLongitude, maxLat, MaxLongitude);
        }

        double growEast = distFromWest - span;
        double growWest = 360.0 - distFromWest;
        return growEast <= growWest
            ? new GeoBounds(minLat, west, maxLat, lon)
            : new GeoBounds(minLat, lon, maxLat, east);
    }
}

/// <summary>Canonical slippy-map XYZ tile coordinate with retina scale factor (<c>1</c> or <c>2</c>).</summary>
public readonly record struct MapTileKey(int Z, int X, int Y, byte ScaleFactor = 1)
{
    /// <summary>True when <see cref="ScaleFactor"/> requests HiDPI <c>@2x</c> imagery.</summary>
    public bool IsRetina => ScaleFactor >= 2;

    /// <summary>Returns the ancestor tile <paramref name="levelsUp"/> zoom levels above this tile.</summary>
    public MapTileKey GetAncestor(int levelsUp, byte? scaleOverride = null)
    {
        int shift = Math.Clamp(levelsUp, 0, Math.Max(0, Z));
        return new MapTileKey(Z - shift, X >> shift, Y >> shift, scaleOverride ?? ScaleFactor);
    }

    /// <summary>Formats this key into the canonical <c>z/x/y@Sx</c> cache identifier.</summary>
    public string ToCacheKey() =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{Z}/{X}/{Y}@{ScaleFactor}x");

    /// <summary>Parses a canonical <c>z/x/y@Sx</c> cache key without managed string allocations.</summary>
    public static bool TryParseCacheKey(ReadOnlySpan<char> cacheKey, out MapTileKey key)
    {
        key = default;
        int s1 = cacheKey.IndexOf('/');
        if (s1 <= 0)
        {
            return false;
        }

        ReadOnlySpan<char> rem1 = cacheKey.Slice(s1 + 1);
        int s2 = rem1.IndexOf('/');
        if (s2 <= 0)
        {
            return false;
        }

        ReadOnlySpan<char> rem2 = rem1.Slice(s2 + 1);
        int at = rem2.IndexOf('@');
        if (at <= 0 || at + 2 >= rem2.Length || rem2[rem2.Length - 1] != 'x')
        {
            return false;
        }

        if (!int.TryParse(cacheKey.Slice(0, s1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int z) ||
            !int.TryParse(rem1.Slice(0, s2), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int x) ||
            !int.TryParse(rem2.Slice(0, at), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int y) ||
            !byte.TryParse(rem2.Slice(at + 1, rem2.Length - at - 2), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out byte scale))
        {
            return false;
        }

        if (z < 0 || x < 0 || y < 0 || scale == 0)
        {
            return false;
        }

        key = new MapTileKey(z, x, y, scale);
        return true;
    }
}

/// <summary>Tile placement returned by <see cref="WebMercatorProjection.TilesCovering"/> supporting multi-copy low-zoom world wrapping.</summary>
public readonly record struct CoveringTile(int Z, int UnwrappedX, int WrappedX, int Y)
{
    /// <summary>Builds the wrapped <see cref="MapTileKey"/> at <paramref name="scaleFactor"/>.</summary>
    public MapTileKey ToTileKey(byte scaleFactor = 1) => new(Z, WrappedX, Y, scaleFactor);
}

/// <summary>Destination and normalized source UV rectangle for drawing a tile or ancestor sub-rectangle into <see cref="CanvasDrawContext.DrawImageRect"/>.</summary>
public readonly record struct TileDrawRect(
    float DstX,
    float DstY,
    float DstWidth,
    float DstHeight,
    float SrcX = 0f,
    float SrcY = 0f,
    float SrcWidth = 1f,
    float SrcHeight = 1f);

/// <summary>Discrete metric scale-bar step with pre-allocated UTF-8 label bytes (0 B steady-state GC).</summary>
public readonly struct ScaleBarStep
{
    /// <summary>Logical bar width in points.</summary>
    public readonly float WidthPt;

    /// <summary>Physical ground distance represented by the bar, in meters.</summary>
    public readonly double Meters;

    /// <summary>Pre-allocated UTF-8 label bytes (e.g. <c>"500 m"u8</c>, <c>"2 km"u8</c>).</summary>
    public readonly byte[] LabelUtf8;

    internal ScaleBarStep(float widthPt, double meters, byte[] labelUtf8)
    {
        WidthPt = widthPt;
        Meters = meters;
        LabelUtf8 = labelUtf8;
    }
}

/// <summary>
/// Frame-matched geographic projector for custom map engines (e.g., 3D tilted Mercator or spherical
/// globe projections in <c>Ravia.MapLibre</c>). Implementations must allocate 0 bytes on the managed
/// GC heap during steady-state <see cref="TryProject"/> / <see cref="Unproject"/> calls.
/// </summary>
public interface IMapProjector
{
    /// <summary>
    /// Projects WGS-84 (<paramref name="latitude"/>, <paramref name="longitude"/>) into viewport-local
    /// logical coordinates. Returns <c>false</c> when the point is occluded (e.g., on the far side of
    /// a 3D globe) or cannot be projected cleanly.
    /// </summary>
    bool TryProject(double latitude, double longitude, out float localX, out float localY);

    /// <summary>Unprojects viewport-local logical coordinates back to a WGS-84 <see cref="GeoPoint"/>.</summary>
    GeoPoint Unproject(float localX, float localY);

    /// <summary>Returns approximate ground meters per logical point at <paramref name="latitude"/>.</summary>
    double MetersPerPixelAt(double latitude);
}

/// <summary>
/// Immutable zero-boxing viewport snapshot cascaded from <see cref="MapView"/> (or a custom map host
/// such as <c>MapLibreView</c>) to descendant <see cref="MapMarker"/> overlays (0 B steady-state GC).
/// </summary>
public readonly record struct MapViewportSnapshot(
    double CenterLatitude,
    double CenterLongitude,
    double Zoom,
    float Width,
    float Height,
    float DpiScale,
    int TileSize,
    uint Version,
    IMapProjector? CustomProjector = null)
{
    /// <summary>True when the owning map view has settled non-zero dimensions.</summary>
    public bool HasSettledSize => Width > 0f && Height > 0f && double.IsFinite(Zoom);

    /// <summary>Zero-boxing structural equality avoiding <c>EqualityComparer&lt;T&gt;.Default</c> on Mono WASM.</summary>
    public bool Equals(MapViewportSnapshot other) =>
        CenterLatitude.Equals(other.CenterLatitude) &&
        CenterLongitude.Equals(other.CenterLongitude) &&
        Zoom.Equals(other.Zoom) &&
        Width.Equals(other.Width) &&
        Height.Equals(other.Height) &&
        DpiScale.Equals(other.DpiScale) &&
        TileSize == other.TileSize &&
        Version == other.Version &&
        ReferenceEquals(CustomProjector, other.CustomProjector);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(CenterLatitude);
        hash.Add(CenterLongitude);
        hash.Add(Zoom);
        hash.Add(Width);
        hash.Add(Height);
        hash.Add(DpiScale);
        hash.Add(TileSize);
        hash.Add(Version);
        hash.Add(CustomProjector);
        return hash.ToHashCode();
    }

    /// <summary>Creates a <see cref="MapViewportSnapshot"/> backed by a frame-matched <see cref="IMapProjector"/>.</summary>
    public static MapViewportSnapshot ForProjector(
        IMapProjector projector,
        double centerLatitude,
        double centerLongitude,
        double zoom,
        float width,
        float height,
        float dpiScale,
        uint version)
    {
        ArgumentNullException.ThrowIfNull(projector);
        return new MapViewportSnapshot(
            centerLatitude,
            centerLongitude,
            zoom,
            width,
            height,
            dpiScale,
            TileSize: 512,
            version,
            CustomProjector: projector);
    }

    /// <summary>
    /// Projects (<paramref name="latitude"/>, <paramref name="longitude"/>) into viewport-local
    /// logical coordinates. Returns <c>false</c> when occluded (e.g., far side of a 3D globe) or non-finite.
    /// </summary>
    public bool TryProject(double latitude, double longitude, out float localX, out float localY)
    {
        if (CustomProjector is not null)
        {
            if (CustomProjector.TryProject(latitude, longitude, out localX, out localY) &&
                float.IsFinite(localX) &&
                float.IsFinite(localY))
            {
                return true;
            }

            localX = float.NaN;
            localY = float.NaN;
            return false;
        }

        WebMercatorProjection.ProjectToViewport(
            latitude,
            longitude,
            CenterLatitude,
            CenterLongitude,
            Zoom,
            Width,
            Height,
            TileSize,
            out localX,
            out localY);
        return float.IsFinite(localX) && float.IsFinite(localY);
    }

    /// <summary>
    /// Projects (<paramref name="latitude"/>, <paramref name="longitude"/>) into canvas-local
    /// logical coordinates, delegating to <see cref="CustomProjector"/> when present or selecting the
    /// horizontally wrapped Web Mercator copy nearest to the viewport center.
    /// </summary>
    public void Project(double latitude, double longitude, out float localX, out float localY) =>
        _ = TryProject(latitude, longitude, out localX, out localY);

    /// <summary>Unprojects canvas-local logical coordinates back to a WGS-84 <see cref="GeoPoint"/>.</summary>
    public GeoPoint Unproject(float localX, float localY) =>
        CustomProjector is not null
            ? CustomProjector.Unproject(localX, localY)
            : WebMercatorProjection.UnprojectFromViewport(
                localX,
                localY,
                CenterLatitude,
                CenterLongitude,
                Zoom,
                Width,
                Height,
                TileSize);
}
