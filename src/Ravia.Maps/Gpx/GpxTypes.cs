namespace Ravia.Maps;

/// <summary>Single GPX track, route, or waypoint coordinate with optional elevation and timestamp.</summary>
public readonly record struct GpxPoint(
    double Latitude,
    double Longitude,
    double? ElevationMeters = null,
    DateTimeOffset? TimestampUtc = null)
{
    /// <summary>Converts this point to a <see cref="GeoPoint"/>.</summary>
    public GeoPoint ToGeoPoint() => new(Latitude, Longitude);
}

/// <summary>Named GPX waypoint (<c>&lt;wpt&gt;</c>).</summary>
public sealed class GpxWaypoint
{
    /// <summary>Creates a <see cref="GpxWaypoint"/>.</summary>
    public GpxWaypoint(double latitude, double longitude, string? name = null, string? description = null, double? elevationMeters = null)
    {
        Latitude = latitude;
        Longitude = longitude;
        Name = name ?? string.Empty;
        Description = description ?? string.Empty;
        ElevationMeters = elevationMeters;
    }

    /// <summary>Waypoint latitude in degrees.</summary>
    public double Latitude { get; }

    /// <summary>Waypoint longitude in degrees.</summary>
    public double Longitude { get; }

    /// <summary>Optional waypoint name (<c>&lt;name&gt;</c>).</summary>
    public string Name { get; }

    /// <summary>Optional waypoint description (<c>&lt;desc&gt;</c>).</summary>
    public string Description { get; }

    /// <summary>Optional elevation in meters (<c>&lt;ele&gt;</c>).</summary>
    public double? ElevationMeters { get; }

    /// <summary>Returns this waypoint as a <see cref="GeoPoint"/>.</summary>
    public GeoPoint ToGeoPoint() => new(Latitude, Longitude);
}

/// <summary>GPX track (<c>&lt;trk&gt;</c>) containing one or more continuous segments (<c>&lt;trkseg&gt;</c>).</summary>
public sealed class GpxTrack
{
    /// <summary>Creates a <see cref="GpxTrack"/>.</summary>
    public GpxTrack(string? name, IReadOnlyList<IReadOnlyList<GpxPoint>> segments)
    {
        Name = name ?? string.Empty;
        Segments = segments ?? Array.Empty<IReadOnlyList<GpxPoint>>();
    }

    /// <summary>Optional track name (<c>&lt;name&gt;</c>).</summary>
    public string Name { get; }

    /// <summary>Ordered continuous track segments.</summary>
    public IReadOnlyList<IReadOnlyList<GpxPoint>> Segments { get; }
}

/// <summary>GPX route (<c>&lt;rte&gt;</c>) containing ordered route points (<c>&lt;rtept&gt;</c>).</summary>
public sealed class GpxRoute
{
    /// <summary>Creates a <see cref="GpxRoute"/>.</summary>
    public GpxRoute(string? name, IReadOnlyList<GpxPoint> points)
    {
        Name = name ?? string.Empty;
        Points = points ?? Array.Empty<GpxPoint>();
    }

    /// <summary>Optional route name (<c>&lt;name&gt;</c>).</summary>
    public string Name { get; }

    /// <summary>Ordered route points.</summary>
    public IReadOnlyList<GpxPoint> Points { get; }
}

/// <summary>Immutable parsed GPX 1.0/1.1 document containing tracks, routes, and waypoints.</summary>
public sealed class GpxDocument
{
    /// <summary>Creates a <see cref="GpxDocument"/>.</summary>
    public GpxDocument(
        string? name,
        IReadOnlyList<GpxTrack> tracks,
        IReadOnlyList<GpxRoute> routes,
        IReadOnlyList<GpxWaypoint> waypoints)
    {
        Name = name ?? string.Empty;
        Tracks = tracks ?? Array.Empty<GpxTrack>();
        Routes = routes ?? Array.Empty<GpxRoute>();
        Waypoints = waypoints ?? Array.Empty<GpxWaypoint>();
    }

    /// <summary>Optional document metadata name.</summary>
    public string Name { get; }

    /// <summary>Parsed <c>&lt;trk&gt;</c> entries.</summary>
    public IReadOnlyList<GpxTrack> Tracks { get; }

    /// <summary>Parsed <c>&lt;rte&gt;</c> entries.</summary>
    public IReadOnlyList<GpxRoute> Routes { get; }

    /// <summary>Parsed <c>&lt;wpt&gt;</c> entries.</summary>
    public IReadOnlyList<GpxWaypoint> Waypoints { get; }

    /// <summary>Computes the tight geographic bounds enclosing all tracks, routes, and waypoints.</summary>
    public bool TryGetBounds(out GeoBounds bounds)
    {
        GeoBounds acc = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
        bool any = false;

        for (int t = 0; t < Tracks.Count; t++)
        {
            IReadOnlyList<IReadOnlyList<GpxPoint>> segs = Tracks[t].Segments;
            for (int s = 0; s < segs.Count; s++)
            {
                IReadOnlyList<GpxPoint> pts = segs[s];
                for (int p = 0; p < pts.Count; p++)
                {
                    acc = any ? acc.Include(pts[p].ToGeoPoint()) : IncludeFirst(pts[p].ToGeoPoint(), ref any);
                }
            }
        }

        for (int r = 0; r < Routes.Count; r++)
        {
            IReadOnlyList<GpxPoint> pts = Routes[r].Points;
            for (int p = 0; p < pts.Count; p++)
            {
                acc = any ? acc.Include(pts[p].ToGeoPoint()) : IncludeFirst(pts[p].ToGeoPoint(), ref any);
            }
        }

        for (int w = 0; w < Waypoints.Count; w++)
        {
            acc = any ? acc.Include(Waypoints[w].ToGeoPoint()) : IncludeFirst(Waypoints[w].ToGeoPoint(), ref any);
        }

        bounds = any ? acc : default;
        return any;
    }

    /// <summary>Converts all track segments and routes in this document into styled <see cref="MapPolyline"/> overlays.</summary>
    public MapPolyline[] ToPolylines(
        ColorToken strokeColor,
        float strokeWidth = 3.5f,
        ColorToken casingColor = default,
        float casingWidth = 0f,
        float dashLength = 0f,
        float gapLength = 0f)
    {
        var list = new List<MapPolyline>(Tracks.Count + Routes.Count);

        for (int t = 0; t < Tracks.Count; t++)
        {
            IReadOnlyList<IReadOnlyList<GpxPoint>> segs = Tracks[t].Segments;
            for (int s = 0; s < segs.Count; s++)
            {
                IReadOnlyList<GpxPoint> seg = segs[s];
                if (seg.Count < 2)
                {
                    continue;
                }

                var coords = new GeoPoint[seg.Count];
                for (int i = 0; i < seg.Count; i++)
                {
                    coords[i] = seg[i].ToGeoPoint();
                }

                list.Add(new MapPolyline(coords, strokeColor, strokeWidth, casingColor, casingWidth, dashLength, gapLength));
            }
        }

        for (int r = 0; r < Routes.Count; r++)
        {
            IReadOnlyList<GpxPoint> pts = Routes[r].Points;
            if (pts.Count < 2)
            {
                continue;
            }

            var coords = new GeoPoint[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                coords[i] = pts[i].ToGeoPoint();
            }

            list.Add(new MapPolyline(coords, strokeColor, strokeWidth, casingColor, casingWidth, dashLength, gapLength));
        }

        return list.ToArray();
    }

    private static GeoBounds IncludeFirst(GeoPoint pt, ref bool any)
    {
        if (!pt.IsFinite)
        {
            return default;
        }

        any = true;
        GeoPoint n = pt.Normalized();
        return new GeoBounds(n.Latitude, n.Longitude, n.Latitude, n.Longitude);
    }
}

/// <summary>Styled geographic polyline overlay rendered over <see cref="MapView"/> with optional contrast casing and dashing.</summary>
public sealed class MapPolyline
{
    /// <summary>Creates a <see cref="MapPolyline"/> from <paramref name="points"/>.</summary>
    public MapPolyline(
        GeoPoint[] points,
        ColorToken strokeColor,
        float strokeWidth = 3.5f,
        ColorToken casingColor = default,
        float casingWidth = 0f,
        float dashLength = 0f,
        float gapLength = 0f,
        bool closed = false)
    {
        ArgumentNullException.ThrowIfNull(points);
        Points = points;
        StrokeColor = strokeColor;
        StrokeWidth = float.IsFinite(strokeWidth) && strokeWidth > 0f ? strokeWidth : 3f;
        CasingColor = casingColor;
        CasingWidth = float.IsFinite(casingWidth) && casingWidth > 0f ? casingWidth : 0f;
        DashLength = float.IsFinite(dashLength) && dashLength > 0f ? dashLength : 0f;
        GapLength = float.IsFinite(gapLength) && gapLength >= 0f ? gapLength : 0f;
        Closed = closed;
    }

    /// <summary>Ordered WGS-84 polyline vertices.</summary>
    public GeoPoint[] Points { get; }

    /// <summary>Primary stroke color token.</summary>
    public ColorToken StrokeColor { get; }

    /// <summary>Primary stroke thickness in logical points.</summary>
    public float StrokeWidth { get; }

    /// <summary>Optional contrast casing/halo color drawn behind the primary stroke.</summary>
    public ColorToken CasingColor { get; }

    /// <summary>Optional contrast casing thickness in logical points (<c>0</c> disables casing).</summary>
    public float CasingWidth { get; }

    /// <summary>Optional dash length in logical points (<c>0</c> = solid line).</summary>
    public float DashLength { get; }

    /// <summary>Optional gap length between dashes in logical points.</summary>
    public float GapLength { get; }

    /// <summary>True to connect the last vertex back to the first vertex.</summary>
    public bool Closed { get; }

    /// <summary>Computes the tight geographic bounds of this polyline.</summary>
    public bool TryGetBounds(out GeoBounds bounds) => GeoBounds.TryFromPoints(Points, out bounds);
}
