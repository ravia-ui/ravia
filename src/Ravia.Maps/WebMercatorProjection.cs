namespace Ravia.Maps;

/// <summary>
/// Double-precision EPSG:3857 Web Mercator projection math for 2D slippy maps (0 B steady-state GC).
/// </summary>
public static class WebMercatorProjection
{
    /// <summary>Maximum representable Web Mercator latitude in degrees (<c>atan(sinh(π)) * 180 / π</c>).</summary>
    public const double MaxLatitude = 85.05112877980659;

    /// <summary>Standard logical slippy tile edge length in points.</summary>
    public const int DefaultTileSize = 256;

    /// <summary>Equatorial Earth radius in meters (WGS-84 / EPSG:3857).</summary>
    public const double EarthRadiusMeters = 6_378_137.0;

    /// <summary>Equatorial circumference in meters (<c>2πR</c>).</summary>
    public const double EarthCircumferenceMeters = 2.0 * Math.PI * EarthRadiusMeters;

    /// <summary>Sub-pixel logical overlap applied to rendered tile quads to prevent fractional-zoom seams.</summary>
    public const float TileSeamOverlapPt = 0.5f;

    private static readonly (double Meters, byte[] Utf8)[] MetricScaleSteps =
    [
        (1, "1 m"u8.ToArray()),
        (2, "2 m"u8.ToArray()),
        (5, "5 m"u8.ToArray()),
        (10, "10 m"u8.ToArray()),
        (20, "20 m"u8.ToArray()),
        (50, "50 m"u8.ToArray()),
        (100, "100 m"u8.ToArray()),
        (200, "200 m"u8.ToArray()),
        (500, "500 m"u8.ToArray()),
        (1_000, "1 km"u8.ToArray()),
        (2_000, "2 km"u8.ToArray()),
        (5_000, "5 km"u8.ToArray()),
        (10_000, "10 km"u8.ToArray()),
        (20_000, "20 km"u8.ToArray()),
        (50_000, "50 km"u8.ToArray()),
        (100_000, "100 km"u8.ToArray()),
        (200_000, "200 km"u8.ToArray()),
        (500_000, "500 km"u8.ToArray()),
        (1_000_000, "1000 km"u8.ToArray()),
        (2_000_000, "2000 km"u8.ToArray()),
        (5_000_000, "5000 km"u8.ToArray()),
    ];

    /// <summary>Clamps <paramref name="latitude"/> into <c>[-MaxLatitude, +MaxLatitude]</c> (non-finite maps to <c>0</c>).</summary>
    public static double ClampLatitude(double latitude) =>
        double.IsFinite(latitude) ? Math.Clamp(latitude, -MaxLatitude, MaxLatitude) : 0.0;

    /// <summary>Wraps <paramref name="longitude"/> into <c>[-180, 180)</c> (non-finite maps to <c>0</c>).</summary>
    public static double NormalizeLongitude(double longitude)
    {
        if (!double.IsFinite(longitude))
        {
            return 0.0;
        }

        double wrapped = ((longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
        return wrapped == 180.0 ? -180.0 : wrapped;
    }

    /// <summary>Total world width/height in logical pixels at continuous <paramref name="zoom"/>.</summary>
    public static double WorldSize(double zoom, int tileSize = DefaultTileSize)
    {
        int safeTile = tileSize > 0 ? tileSize : DefaultTileSize;
        double safeZoom = double.IsFinite(zoom) ? Math.Clamp(zoom, 0.0, 24.0) : 0.0;
        return safeTile * Math.Pow(2.0, safeZoom);
    }

    /// <summary>Projects WGS-84 (<paramref name="latitude"/>, <paramref name="longitude"/>) to global world logical pixels at <paramref name="zoom"/>.</summary>
    public static void ProjectWorld(
        double latitude,
        double longitude,
        double zoom,
        out double worldX,
        out double worldY,
        int tileSize = DefaultTileSize)
    {
        double world = WorldSize(zoom, tileSize);
        double latRad = ClampLatitude(latitude) * (Math.PI / 180.0);
        double lon = NormalizeLongitude(longitude);

        worldX = ((lon + 180.0) / 360.0) * world;
        double sinLat = Math.Sin(latRad);
        double yNorm = 0.5 - (Math.Log((1.0 + sinLat) / (1.0 - sinLat)) / (4.0 * Math.PI));
        worldY = Math.Clamp(yNorm, 0.0, 1.0) * world;
    }

    /// <summary>Projects an arbitrary unwrapped longitude (preserving antimeridian continuity) into global world logical pixels.</summary>
    public static void ProjectWorldUnwrapped(
        double latitude,
        double unwrappedLongitude,
        double zoom,
        out double worldX,
        out double worldY,
        int tileSize = DefaultTileSize)
    {
        double world = WorldSize(zoom, tileSize);
        double latRad = ClampLatitude(latitude) * (Math.PI / 180.0);
        double lon = double.IsFinite(unwrappedLongitude) ? unwrappedLongitude : 0.0;

        worldX = ((lon + 180.0) / 360.0) * world;
        double sinLat = Math.Sin(latRad);
        double yNorm = 0.5 - (Math.Log((1.0 + sinLat) / (1.0 - sinLat)) / (4.0 * Math.PI));
        worldY = Math.Clamp(yNorm, 0.0, 1.0) * world;
    }

    /// <summary>Unprojects global world logical pixels at <paramref name="zoom"/> back to WGS-84 <see cref="GeoPoint"/>.</summary>
    public static GeoPoint UnprojectWorld(
        double worldX,
        double worldY,
        double zoom,
        int tileSize = DefaultTileSize)
    {
        double world = WorldSize(zoom, tileSize);
        double xNorm = double.IsFinite(worldX) ? worldX / world : 0.5;
        double yNorm = double.IsFinite(worldY) ? Math.Clamp(worldY / world, 0.0, 1.0) : 0.5;

        double lon = NormalizeLongitude((xNorm * 360.0) - 180.0);
        double n = Math.PI - (2.0 * Math.PI * yNorm);
        double lat = Math.Atan(Math.Sinh(n)) * (180.0 / Math.PI);
        return new GeoPoint(ClampLatitude(lat), lon);
    }

    /// <summary>
    /// Projects (<paramref name="latitude"/>, <paramref name="longitude"/>) into canvas-local
    /// logical coordinates for a viewport centered on (<paramref name="centerLat"/>, <paramref name="centerLon"/>),
    /// choosing the shortest wrapped horizontal delta across the antimeridian.
    /// </summary>
    public static void ProjectToViewport(
        double latitude,
        double longitude,
        double centerLat,
        double centerLon,
        double zoom,
        float viewportWidth,
        float viewportHeight,
        int tileSize,
        out float localX,
        out float localY)
    {
        double world = WorldSize(zoom, tileSize);
        ProjectWorld(centerLat, centerLon, zoom, out double cx, out double cy, tileSize);
        ProjectWorld(latitude, longitude, zoom, out double px, out double py, tileSize);

        double dx = px - cx;
        double halfWorld = world * 0.5;
        if (dx > halfWorld)
        {
            dx -= world;
        }
        else if (dx < -halfWorld)
        {
            dx += world;
        }

        localX = (float)((viewportWidth * 0.5) + dx);
        localY = (float)((viewportHeight * 0.5) + (py - cy));
    }

    /// <summary>Unprojects canvas-local logical coordinates back to a WGS-84 <see cref="GeoPoint"/>.</summary>
    public static GeoPoint UnprojectFromViewport(
        float localX,
        float localY,
        double centerLat,
        double centerLon,
        double zoom,
        float viewportWidth,
        float viewportHeight,
        int tileSize = DefaultTileSize)
    {
        ProjectWorld(centerLat, centerLon, zoom, out double cx, out double cy, tileSize);
        double wx = cx + (localX - (viewportWidth * 0.5));
        double wy = cy + (localY - (viewportHeight * 0.5));
        return UnprojectWorld(wx, wy, zoom, tileSize);
    }

    /// <summary>Wraps a tile X index into <c>[0, 2^z - 1]</c>.</summary>
    public static int WrapTileX(int x, int z)
    {
        int n = 1 << Math.Clamp(z, 0, 24);
        int m = x % n;
        return m < 0 ? m + n : m;
    }

    /// <summary>
    /// Populates <paramref name="destination"/> with all slippy tiles covering the viewport at
    /// integer zoom <paramref name="tileZoom"/> (supporting repeated horizontal world copies when
    /// the viewport is wider than one world), returning the number of tiles written (0 B GC).
    /// </summary>
    public static int TilesCovering(
        double centerLat,
        double centerLon,
        double zoom,
        int tileZoom,
        float viewportWidth,
        float viewportHeight,
        Span<CoveringTile> destination,
        int tileSize = DefaultTileSize)
    {
        if (destination.IsEmpty || viewportWidth <= 0f || viewportHeight <= 0f)
        {
            return 0;
        }

        int safeTile = tileSize > 0 ? tileSize : DefaultTileSize;
        int z = Math.Clamp(tileZoom, 0, 24);
        int maxIndex = (1 << z) - 1;
        double scaleToTileZoom = Math.Pow(2.0, z - zoom);

        ProjectWorld(centerLat, centerLon, zoom, out double cx, out double cy, safeTile);
        double leftWorld = (cx - (viewportWidth * 0.5)) * scaleToTileZoom;
        double rightWorld = (cx + (viewportWidth * 0.5)) * scaleToTileZoom;
        double topWorld = (cy - (viewportHeight * 0.5)) * scaleToTileZoom;
        double bottomWorld = (cy + (viewportHeight * 0.5)) * scaleToTileZoom;

        int minTileX = (int)Math.Floor(leftWorld / safeTile);
        int maxTileX = (int)Math.Floor((rightWorld - 1e-6) / safeTile);
        int minTileY = Math.Clamp((int)Math.Floor(topWorld / safeTile), 0, maxIndex);
        int maxTileY = Math.Clamp((int)Math.Floor((bottomWorld - 1e-6) / safeTile), 0, maxIndex);

        int count = 0;
        for (int ty = minTileY; ty <= maxTileY; ty++)
        {
            for (int tx = minTileX; tx <= maxTileX; tx++)
            {
                if (count >= destination.Length)
                {
                    return count;
                }

                destination[count++] = new CoveringTile(z, tx, WrapTileX(tx, z), ty);
            }
        }

        return count;
    }

    /// <summary>
    /// Computes the destination canvas rectangle for <paramref name="tile"/> at continuous
    /// <paramref name="zoom"/>, inflating right/bottom edges by <see cref="TileSeamOverlapPt"/>
    /// to prevent 1px seams during fractional zoom.
    /// </summary>
    public static TileDrawRect TileRect(
        CoveringTile tile,
        double centerLat,
        double centerLon,
        double zoom,
        float viewportWidth,
        float viewportHeight,
        int tileSize = DefaultTileSize)
    {
        int safeTile = tileSize > 0 ? tileSize : DefaultTileSize;
        double tileSpanAtZoom = safeTile * Math.Pow(2.0, zoom - tile.Z);
        ProjectWorld(centerLat, centerLon, zoom, out double cx, out double cy, safeTile);

        double originX = (viewportWidth * 0.5) - cx;
        double originY = (viewportHeight * 0.5) - cy;

        float x = (float)(originX + (tile.UnwrappedX * tileSpanAtZoom));
        float y = (float)(originY + (tile.Y * tileSpanAtZoom));
        float size = (float)tileSpanAtZoom + TileSeamOverlapPt;
        return new TileDrawRect(x, y, size, size);
    }

    /// <summary>
    /// Computes normalized ancestor UV sub-rect coordinates (<c>[0, 1]</c>) for rendering a child
    /// tile <paramref name="childX"/>, <paramref name="childY"/> from an ancestor
    /// <paramref name="levelsUp"/> zoom levels above it.
    /// </summary>
    public static TileDrawRect WithAncestorSubRect(in TileDrawRect dstRect, int childX, int childY, int levelsUp)
    {
        int shift = Math.Clamp(levelsUp, 0, 12);
        if (shift == 0)
        {
            return dstRect;
        }

        int cells = 1 << shift;
        int mask = cells - 1;
        float sub = 1f / cells;
        float srcX = (childX & mask) * sub;
        float srcY = (childY & mask) * sub;
        return dstRect with
        {
            SrcX = srcX,
            SrcY = srcY,
            SrcWidth = sub,
            SrcHeight = sub,
        };
    }

    /// <summary>
    /// Computes the center and fractional zoom that fits <paramref name="bounds"/> inside
    /// (<paramref name="viewportWidth"/>, <paramref name="viewportHeight"/>) with logical
    /// <paramref name="paddingPt"/> margin.
    /// </summary>
    public static void FitBounds(
        GeoBounds bounds,
        float viewportWidth,
        float viewportHeight,
        float paddingPt,
        double minZoom,
        double maxZoom,
        out GeoPoint center,
        out double zoom,
        int tileSize = DefaultTileSize)
    {
        int safeTile = tileSize > 0 ? tileSize : DefaultTileSize;
        double clampedMin = double.IsFinite(minZoom) ? Math.Clamp(minZoom, 0.0, 22.0) : 0.0;
        double clampedMax = double.IsFinite(maxZoom) ? Math.Clamp(maxZoom, clampedMin, 22.0) : 20.0;

        if (!bounds.IsValid)
        {
            center = GeoPoint.Zero;
            zoom = clampedMin;
            return;
        }

        double pad = float.IsFinite(paddingPt) && paddingPt > 0f ? paddingPt : 0f;
        double availW = Math.Max(1.0, viewportWidth - (2.0 * pad));
        double availH = Math.Max(1.0, viewportHeight - (2.0 * pad));

        double minLon = double.IsFinite(bounds.MinLongitude) ? Math.Clamp(bounds.MinLongitude, -180.0, 180.0) : -180.0;
        double maxLon = double.IsFinite(bounds.MaxLongitude) ? Math.Clamp(bounds.MaxLongitude, -180.0, 180.0) : 180.0;
        double unwrappedMaxLon = minLon <= maxLon ? maxLon : maxLon + 360.0;
        ProjectWorldUnwrapped(bounds.MaxLatitude, minLon, 0.0, out double minX, out double minY, safeTile);
        ProjectWorldUnwrapped(bounds.MinLatitude, unwrappedMaxLon, 0.0, out double maxX, out double maxY, safeTile);

        double spanX = Math.Abs(maxX - minX);
        double spanY = Math.Abs(maxY - minY);
        double midX = (minX + maxX) * 0.5;
        double midY = (minY + maxY) * 0.5;
        center = UnprojectWorld(midX, midY, 0.0, safeTile);

        if (spanX < 1e-9 && spanY < 1e-9)
        {
            zoom = Math.Clamp(14.0, clampedMin, clampedMax);
            return;
        }

        double zoomX = spanX > 1e-9 ? Math.Log2(availW / spanX) : clampedMax;
        double zoomY = spanY > 1e-9 ? Math.Log2(availH / spanY) : clampedMax;
        zoom = Math.Clamp(Math.Min(zoomX, zoomY), clampedMin, clampedMax);
    }

    /// <summary>Returns ground meters per logical pixel at (<paramref name="latitude"/>, <paramref name="zoom"/>).</summary>
    public static double MetersPerLogicalPixel(double latitude, double zoom, int tileSize = DefaultTileSize)
    {
        double latRad = ClampLatitude(latitude) * (Math.PI / 180.0);
        double world = WorldSize(zoom, tileSize);
        return (EarthCircumferenceMeters * Math.Cos(latRad)) / world;
    }

    /// <summary>
    /// Selects a clean discrete 1-2-5 metric <see cref="ScaleBarStep"/> fitting within
    /// <paramref name="maxWidthPt"/> (0 B steady-state GC).
    /// </summary>
    public static ScaleBarStep SelectScaleBarStep(
        double latitude,
        double zoom,
        float maxWidthPt = 110f,
        int tileSize = DefaultTileSize)
    {
        float safeMax = float.IsFinite(maxWidthPt) && maxWidthPt >= 24f ? maxWidthPt : 110f;
        double mpp = MetersPerLogicalPixel(latitude, zoom, tileSize);
        if (!double.IsFinite(mpp) || mpp <= 0.0)
        {
            return new ScaleBarStep(48f, MetricScaleSteps[0].Meters, MetricScaleSteps[0].Utf8);
        }

        double maxMeters = mpp * safeMax;
        int chosen = 0;
        for (int i = 0; i < MetricScaleSteps.Length; i++)
        {
            if (MetricScaleSteps[i].Meters <= maxMeters)
            {
                chosen = i;
            }
            else
            {
                break;
            }
        }

        double meters = MetricScaleSteps[chosen].Meters;
        float widthPt = (float)Math.Clamp(meters / mpp, 24.0, safeMax);
        return new ScaleBarStep(widthPt, meters, MetricScaleSteps[chosen].Utf8);
    }
}
