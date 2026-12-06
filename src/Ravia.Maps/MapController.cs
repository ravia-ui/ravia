namespace Ravia.Maps;

/// <summary>
/// Observable camera controller for <see cref="MapView"/> owning center coordinate, fractional zoom,
/// zoom bounds, failed-tile retry epoch, and async viewport tile pre-warming for offscreen export.
/// </summary>
public sealed class MapController : RaviaObservable
{
    private GeoPoint _center;
    private double _zoom;
    private double _minZoom;
    private double _maxZoom;
    private int _tileSize;
    private uint _cameraVersion = 1;
    private uint _retryEpoch;

    /// <summary>Creates a <see cref="MapController"/> centered at <paramref name="center"/> and <paramref name="zoom"/>.</summary>
    public MapController(
        GeoPoint center = default,
        double zoom = 2.0,
        double minZoom = 0.0,
        double maxZoom = 20.0,
        int tileSize = WebMercatorProjection.DefaultTileSize)
    {
        _tileSize = tileSize > 0 ? tileSize : WebMercatorProjection.DefaultTileSize;
        _minZoom = double.IsFinite(minZoom) ? Math.Clamp(minZoom, 0.0, 22.0) : 0.0;
        _maxZoom = double.IsFinite(maxZoom) ? Math.Clamp(maxZoom, _minZoom, 22.0) : 20.0;
        _center = center.Normalized();
        _zoom = ClampZoom(zoom);
    }

    /// <summary>Current WGS-84 geographic camera center.</summary>
    public GeoPoint Center => _center;

    /// <summary>Current continuous fractional Web Mercator zoom level.</summary>
    public double Zoom => _zoom;

    /// <summary>Minimum allowed zoom level.</summary>
    public double MinZoom => _minZoom;

    /// <summary>Maximum allowed zoom level.</summary>
    public double MaxZoom => _maxZoom;

    /// <summary>Logical slippy tile size in points (default <c>256</c>).</summary>
    public int TileSize => _tileSize;

    /// <summary>Monotonically incrementing version bumped whenever camera state changes.</summary>
    public uint CameraVersion => _cameraVersion;

    /// <summary>Monotonically incrementing epoch bumped by <see cref="RetryFailedTiles"/>.</summary>
    public uint RetryEpoch => _retryEpoch;

    /// <summary>Updates allowed zoom limits and clamps the current <see cref="Zoom"/> if needed.</summary>
    public void SetZoomBounds(double minZoom, double maxZoom)
    {
        double nextMin = double.IsFinite(minZoom) ? Math.Clamp(minZoom, 0.0, 22.0) : 0.0;
        double nextMax = double.IsFinite(maxZoom) ? Math.Clamp(maxZoom, nextMin, 22.0) : 20.0;
        double nextZoom = Math.Clamp(_zoom, nextMin, nextMax);
        if (nextMin == _minZoom && nextMax == _maxZoom && nextZoom == _zoom)
        {
            return;
        }

        _minZoom = nextMin;
        _maxZoom = nextMax;
        _zoom = nextZoom;
        _cameraVersion++;
        NotifyChanged();
    }

    /// <summary>Sets camera <paramref name="center"/> and optional <paramref name="zoom"/> immediately.</summary>
    public void SetView(GeoPoint center, double? zoom = null)
    {
        GeoPoint nextCenter = center.Normalized();
        double nextZoom = zoom.HasValue ? ClampZoom(zoom.Value) : _zoom;
        if (nextCenter == _center && nextZoom == _zoom)
        {
            return;
        }

        _center = nextCenter;
        _zoom = nextZoom;
        _cameraVersion++;
        NotifyChanged();
    }

    /// <summary>
    /// Pans the camera by (<paramref name="deltaX"/>, <paramref name="deltaY"/>) logical pixels
    /// (positive <paramref name="deltaX"/> drags map content right, moving the camera center west).
    /// </summary>
    public void PanByPixels(float deltaX, float deltaY)
    {
        if (!float.IsFinite(deltaX) || !float.IsFinite(deltaY) || (deltaX == 0f && deltaY == 0f))
        {
            return;
        }

        WebMercatorProjection.ProjectWorld(_center.Latitude, _center.Longitude, _zoom, out double cx, out double cy, _tileSize);
        GeoPoint nextCenter = WebMercatorProjection.UnprojectWorld(cx - deltaX, cy - deltaY, _zoom, _tileSize);
        if (nextCenter == _center)
        {
            return;
        }

        _center = nextCenter;
        _cameraVersion++;
        NotifyChanged();
    }

    /// <summary>
    /// Applies an incremental <paramref name="deltaZoom"/> while keeping the geographic point under
    /// canvas-local (<paramref name="focalLocalX"/>, <paramref name="focalLocalY"/>) stationary.
    /// </summary>
    public void ZoomAt(
        double deltaZoom,
        float focalLocalX,
        float focalLocalY,
        float viewportWidth,
        float viewportHeight)
    {
        if (!double.IsFinite(deltaZoom) || deltaZoom == 0.0)
        {
            return;
        }

        double nextZoom = ClampZoom(_zoom + deltaZoom);
        if (Math.Abs(nextZoom - _zoom) <= 1e-9)
        {
            return;
        }

        if (!float.IsFinite(focalLocalX) ||
            !float.IsFinite(focalLocalY) ||
            viewportWidth <= 0f ||
            viewportHeight <= 0f)
        {
            _zoom = nextZoom;
            _cameraVersion++;
            NotifyChanged();
            return;
        }

        GeoPoint anchor = WebMercatorProjection.UnprojectFromViewport(
            focalLocalX,
            focalLocalY,
            _center.Latitude,
            _center.Longitude,
            _zoom,
            viewportWidth,
            viewportHeight,
            _tileSize);

        WebMercatorProjection.ProjectWorld(anchor.Latitude, anchor.Longitude, nextZoom, out double ax, out double ay, _tileSize);
        double nextCenterWorldX = ax - (focalLocalX - (viewportWidth * 0.5));
        double nextCenterWorldY = ay - (focalLocalY - (viewportHeight * 0.5));
        GeoPoint nextCenter = WebMercatorProjection.UnprojectWorld(nextCenterWorldX, nextCenterWorldY, nextZoom, _tileSize);

        _center = nextCenter;
        _zoom = nextZoom;
        _cameraVersion++;
        NotifyChanged();
    }

    /// <summary>Zooms in by <paramref name="delta"/> levels around the viewport center.</summary>
    public void ZoomIn(double delta = 1.0) => SetView(_center, _zoom + Math.Abs(delta));

    /// <summary>Zooms out by <paramref name="delta"/> levels around the viewport center.</summary>
    public void ZoomOut(double delta = 1.0) => SetView(_center, _zoom - Math.Abs(delta));

    /// <summary>Fits <paramref name="bounds"/> into (<paramref name="viewportWidth"/>, <paramref name="viewportHeight"/>) with <paramref name="paddingPt"/> padding.</summary>
    public void FitBounds(GeoBounds bounds, float viewportWidth, float viewportHeight, float paddingPt = 32f)
    {
        if (!bounds.IsValid || viewportWidth <= 0f || viewportHeight <= 0f)
        {
            return;
        }

        WebMercatorProjection.FitBounds(
            bounds,
            viewportWidth,
            viewportHeight,
            paddingPt,
            _minZoom,
            _maxZoom,
            out GeoPoint center,
            out double zoom,
            _tileSize);
        SetView(center, zoom);
    }

    /// <summary>Signals attached <see cref="MapView"/> pipelines to clear failed tile tombstones and re-request visible tiles.</summary>
    public void RetryFailedTiles()
    {
        _retryEpoch++;
        NotifyChanged();
    }

    /// <summary>
    /// Pre-warms all tiles visible for this camera into <paramref name="tileSource"/>'s underlying
    /// <see cref="IMapTileCache"/> so subsequent synchronous <c>RaviaOffscreenRenderer</c> exports
    /// resolve every tile on Frame 1 with zero network blocking or placeholders.
    /// </summary>
    public async Task<int> PrefetchViewportAsync(
        IMapTileSource tileSource,
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 1f,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tileSource);
        if (logicalWidth <= 0f || logicalHeight <= 0f)
        {
            return 0;
        }

        int tileZoom = Math.Clamp((int)Math.Floor(_zoom), tileSource.MinZoom, tileSource.MaxZoom);
        byte scaleFactor = tileSource.SupportsRetina && dpiScale >= 1.5f ? (byte)2 : (byte)1;

        var buffer = new CoveringTile[256];
        int count = WebMercatorProjection.TilesCovering(
            _center.Latitude,
            _center.Longitude,
            _zoom,
            tileZoom,
            logicalWidth,
            logicalHeight,
            buffer,
            _tileSize);

        var unique = new HashSet<MapTileKey>(count);
        int fetched = 0;
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            MapTileKey key = buffer[i].ToTileKey(scaleFactor);
            if (!unique.Add(key))
            {
                continue;
            }

            using UnmanagedByteBuffer? raw = await tileSource.FetchTileAsync(key, ct).ConfigureAwait(false);
            if (raw is not null && raw.Length > 0)
            {
                fetched++;
            }
        }

        return fetched;
    }

    internal MapViewportSnapshot CreateSnapshot(float width, float height, float dpiScale) =>
        new(_center.Latitude, _center.Longitude, _zoom, width, height, dpiScale, _tileSize, _cameraVersion);

    private double ClampZoom(double zoom) =>
        double.IsFinite(zoom) ? Math.Clamp(zoom, _minZoom, _maxZoom) : _minZoom;
}
