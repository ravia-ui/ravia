namespace Ravia.Maps;

/// <summary>
/// Pluggable raster slippy-map tile provider returning compressed PNG/JPEG/WebP tile bytes in a
/// zero-LOH <see cref="UnmanagedByteBuffer"/> (disposed by the caller after decoding).
/// </summary>
public interface IMapTileSource
{
    /// <summary>Stable identifier used to partition disk/memory caches across different map styles.</summary>
    string CacheNamespace { get; }

    /// <summary>Minimum supported integer zoom level.</summary>
    int MinZoom { get; }

    /// <summary>Maximum supported integer zoom level.</summary>
    int MaxZoom { get; }

    /// <summary>Logical tile edge length in points (typically <c>256</c>).</summary>
    int TileSize { get; }

    /// <summary>True when this source supports HiDPI <c>@2x</c> tiles (<see cref="MapTileKey.ScaleFactor"/> == 2).</summary>
    bool SupportsRetina { get; }

    /// <summary>Optional human-readable attribution notice recommended by this tile provider.</summary>
    string Attribution { get; }

    /// <summary>
    /// Asynchronously fetches compressed tile bytes for <paramref name="key"/> into a zero-LOH
    /// <see cref="UnmanagedByteBuffer"/>, or returns <c>null</c> when unavailable.
    /// </summary>
    ValueTask<UnmanagedByteBuffer?> FetchTileAsync(MapTileKey key, CancellationToken ct);

    /// <summary>
    /// Synchronously retrieves compressed tile bytes for <paramref name="key"/> (e.g., from an
    /// offline <see cref="IMapTileCache"/> or procedural generator) for Frame-1
    /// <c>RaviaOffscreenRenderer</c> static export. Returns <c>null</c> if not locally available.
    /// </summary>
    UnmanagedByteBuffer? TryFetchTileSync(MapTileKey key)
    {
        _ = key;
        return null;
    }
}

/// <summary>
/// Pluggable tile byte cache (disk LRU, in-memory LRU, or app-supplied SQLite/MBTiles store)
/// using zero-LOH <see cref="UnmanagedByteBuffer"/> payloads.
/// </summary>
public interface IMapTileCache
{
    /// <summary>Asynchronously reads a cached tile into an <see cref="UnmanagedByteBuffer"/>, or returns <c>null</c> on miss.</summary>
    ValueTask<UnmanagedByteBuffer?> TryReadAsync(string cacheNamespace, MapTileKey key, int maxBytes, CancellationToken ct);

    /// <summary>Synchronously reads a cached tile into an <see cref="UnmanagedByteBuffer"/> (for Frame-1 offscreen export), or returns <c>null</c> on miss.</summary>
    UnmanagedByteBuffer? TryReadSync(string cacheNamespace, MapTileKey key, int maxBytes);

    /// <summary>Writes validated compressed tile bytes into the cache (best-effort; never throws on quota/IO errors).</summary>
    void TryWrite(string cacheNamespace, MapTileKey key, ReadOnlySpan<byte> data);
}

/// <summary>Configuration options for <see cref="HttpMapTileSource"/>.</summary>
public sealed class MapTileOptions
{
    /// <summary>URL template supporting <c>{z}</c>, <c>{x}</c>, <c>{y}</c>, optional <c>{r}</c> (<c>""</c> or <c>"@2x"</c>), and optional <c>{s}</c> subdomains.</summary>
    public required string UrlTemplate { get; init; }

    /// <summary>Stable cache namespace partitioning disk/memory caches by style (defaults to derived template identifier).</summary>
    public string? CacheNamespace { get; init; }

    /// <summary>Minimum supported integer zoom level (default <c>0</c>).</summary>
    public int MinZoom { get; init; }

    /// <summary>Maximum supported integer zoom level (default <c>19</c>).</summary>
    public int MaxZoom { get; init; } = 19;

    /// <summary>Logical tile edge size in points (default <c>256</c>).</summary>
    public int TileSize { get; init; } = WebMercatorProjection.DefaultTileSize;

    /// <summary>True when the server accepts <c>@2x</c> for <c>{r}</c> on HiDPI displays.</summary>
    public bool SupportsRetina { get; init; }

    /// <summary>Optional subdomain rotation list substituted into <c>{s}</c> (e.g., <c>["a", "b", "c"]</c>).</summary>
    public string[]? Subdomains { get; init; }

    /// <summary>Attribution text for this tile provider.</summary>
    public string Attribution { get; init; } = string.Empty;

    /// <summary>HTTP <c>User-Agent</c> header sent with tile requests (required by OSM and many tile servers).</summary>
    public string UserAgent { get; init; } = "Ravia.Maps/0.1 (+https://ravia-ui.dev)";

    /// <summary>Optional extra HTTP request headers (e.g., API keys or <c>Referer</c>).</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; init; }

    /// <summary>Optional pluggable disk/memory/MBTiles cache consulted before network requests.</summary>
    public IMapTileCache? Cache { get; init; }

    /// <summary>When <c>true</c>, serves strictly from <see cref="Cache"/> and never performs HTTP requests.</summary>
    public bool OfflineOnly { get; init; }

    /// <summary>Maximum compressed tile payload size in bytes (default <c>4 MiB</c>).</summary>
    public int MaxTileBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>Per-request HTTP timeout (default <c>15 s</c>).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);
}
