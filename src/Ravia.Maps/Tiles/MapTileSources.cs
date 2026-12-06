namespace Ravia.Maps;

/// <summary>Factory presets for common slippy-map tile sources.</summary>
public static class MapTileSources
{
    /// <summary>Spotgide TileServer-GL raster tile template supporting <c>1x</c> and HiDPI <c>@2x</c> PNG tiles (<c>z = 0..20</c>).</summary>
    public const string SpotgideUrlTemplate = "https://maps.spotgide.com/styles/Spotgide/{z}/{x}/{y}{r}.png";

    /// <summary>Standard OpenStreetMap raster tile template (<c>z = 0..19</c>).</summary>
    public const string OpenStreetMapUrlTemplate = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    /// <summary>
    /// Creates an <see cref="HttpMapTileSource"/> targeting the Spotgide raster slippy tile endpoint
    /// (<c>https://maps.spotgide.com/styles/Spotgide/{z}/{x}/{y}{r}.png</c>, <c>z = 0..20</c>, HiDPI <c>@2x</c> enabled).
    /// </summary>
    public static HttpMapTileSource CreateSpotgide(
        IMapTileCache? cache = null,
        bool offlineOnly = false,
        string? userAgent = null,
        HttpMessageHandler? handler = null) =>
        new(
            new MapTileOptions
            {
                UrlTemplate = SpotgideUrlTemplate,
                CacheNamespace = "spotgide",
                MinZoom = 0,
                MaxZoom = 20,
                TileSize = WebMercatorProjection.DefaultTileSize,
                SupportsRetina = true,
                Attribution = "© OpenMapTiles © OpenStreetMap contributors",
                UserAgent = string.IsNullOrWhiteSpace(userAgent) ? "Ravia.Maps/0.1 (+https://ravia-ui.dev)" : userAgent,
                Cache = cache,
                OfflineOnly = offlineOnly,
            },
            handler);

    /// <summary>
    /// Creates an <see cref="HttpMapTileSource"/> targeting OpenStreetMap standard tiles.
    /// Provide an application-identifying <paramref name="userAgent"/> per OSM tile usage policy.
    /// </summary>
    public static HttpMapTileSource CreateOpenStreetMap(
        string userAgent,
        IMapTileCache? cache = null,
        bool offlineOnly = false,
        HttpMessageHandler? handler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userAgent);
        return new HttpMapTileSource(
            new MapTileOptions
            {
                UrlTemplate = OpenStreetMapUrlTemplate,
                CacheNamespace = "osm-standard",
                MinZoom = 0,
                MaxZoom = 19,
                TileSize = WebMercatorProjection.DefaultTileSize,
                SupportsRetina = false,
                Attribution = "© OpenStreetMap contributors",
                UserAgent = userAgent,
                Cache = cache,
                OfflineOnly = offlineOnly,
            },
            handler);
    }

    /// <summary>Creates a custom URL-template <see cref="HttpMapTileSource"/>.</summary>
    public static HttpMapTileSource CreateUrlTemplate(MapTileOptions options, HttpMessageHandler? handler = null) =>
        new(options, handler);

    /// <summary>Creates a deterministic, zero-network <see cref="ProceduralMapTileSource"/> for offline demos, previews, and tests.</summary>
    public static ProceduralMapTileSource CreateProcedural(bool darkTheme = false) =>
        new(darkTheme);
}
