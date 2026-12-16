using System.Buffers;
using System.Globalization;

namespace Ravia.Maps;

/// <summary>
/// HTTP(S) slippy-map tile source supporting <c>{z}/{x}/{y}{r}</c> retina templates, optional
/// <c>{s}</c> subdomains, pluggable <see cref="IMapTileCache"/>, <see cref="OfflineOnly"/> mode,
/// magic-byte image validation before caching, and zero-LOH streaming into
/// <see cref="UnmanagedByteBuffer"/>.
/// </summary>
public sealed class HttpMapTileSource : IMapTileSource, IDisposable
{
    private const int ChunkSize = 16 * 1024;
    private readonly MapTileOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _disposeClient;
    private readonly string _cacheNamespace;
    private int _disposed;

    /// <summary>Creates an <see cref="HttpMapTileSource"/> with an internally managed <see cref="HttpClient"/>.</summary>
    public HttpMapTileSource(MapTileOptions options, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.UrlTemplate))
        {
            throw new ArgumentException("UrlTemplate must be a non-empty HTTP(S) template.", nameof(options));
        }

        _options = options;
        _cacheNamespace = string.IsNullOrWhiteSpace(options.CacheNamespace)
            ? DiskMapTileCache.SanitizeNamespace(options.UrlTemplate)
            : options.CacheNamespace;

        if (handler is not null)
        {
            _httpClient = new HttpClient(handler, disposeHandler: false);
            _disposeClient = true;
        }
        else if (OperatingSystem.IsBrowser())
        {
            _httpClient = new HttpClient();
            _disposeClient = true;
        }
        else
        {
            var sockets = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                MaxAutomaticRedirections = 5,
            };
            _httpClient = new HttpClient(sockets, disposeHandler: true);
            _disposeClient = true;
        }

        _httpClient.Timeout = options.Timeout > TimeSpan.Zero ? options.Timeout : TimeSpan.FromSeconds(15);
    }

    /// <summary>Creates an <see cref="HttpMapTileSource"/> using a caller-supplied <see cref="HttpClient"/>.</summary>
    public HttpMapTileSource(MapTileOptions options, HttpClient httpClient, bool disposeClient = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);
        if (string.IsNullOrWhiteSpace(options.UrlTemplate))
        {
            throw new ArgumentException("UrlTemplate must be a non-empty HTTP(S) template.", nameof(options));
        }

        _options = options;
        _httpClient = httpClient;
        _disposeClient = disposeClient;
        _cacheNamespace = string.IsNullOrWhiteSpace(options.CacheNamespace)
            ? DiskMapTileCache.SanitizeNamespace(options.UrlTemplate)
            : options.CacheNamespace;
    }

    /// <inheritdoc />
    public string CacheNamespace => _cacheNamespace;

    /// <inheritdoc />
    public int MinZoom => Math.Clamp(_options.MinZoom, 0, 22);

    /// <inheritdoc />
    public int MaxZoom => Math.Clamp(_options.MaxZoom, MinZoom, 22);

    /// <inheritdoc />
    public int TileSize => _options.TileSize > 0 ? _options.TileSize : WebMercatorProjection.DefaultTileSize;

    /// <inheritdoc />
    public bool SupportsRetina => _options.SupportsRetina;

    /// <inheritdoc />
    public string Attribution => _options.Attribution;

    /// <summary>True when network fetches are disabled and only <see cref="MapTileOptions.Cache"/> is consulted.</summary>
    public bool OfflineOnly => _options.OfflineOnly;

    /// <summary>Expands <see cref="MapTileOptions.UrlTemplate"/> for <paramref name="key"/>.</summary>
    public string FormatTileUrl(MapTileKey key)
    {
        string url = _options.UrlTemplate;
        url = url.Replace("{z}", key.Z.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        url = url.Replace("{x}", key.X.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        url = url.Replace("{y}", key.Y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        string retinaSuffix = SupportsRetina && key.IsRetina ? "@2x" : string.Empty;
        url = url.Replace("{r}", retinaSuffix, StringComparison.Ordinal);

        if (_options.Subdomains is { Length: > 0 } subs && url.Contains("{s}", StringComparison.Ordinal))
        {
            int idx = Math.Abs(key.X + key.Y) % subs.Length;
            url = url.Replace("{s}", subs[idx], StringComparison.Ordinal);
        }

        return url;
    }

    /// <inheritdoc />
    public UnmanagedByteBuffer? TryFetchTileSync(MapTileKey key)
    {
        if (Volatile.Read(ref _disposed) != 0 || _options.Cache is null)
        {
            return null;
        }

        int maxBytes = Math.Max(64 * 1024, _options.MaxTileBytes);
        return _options.Cache.TryReadSync(_cacheNamespace, key, maxBytes);
    }

    /// <inheritdoc />
    public async ValueTask<UnmanagedByteBuffer?> FetchTileAsync(MapTileKey key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0)
        {
            return null;
        }

        int maxBytes = Math.Max(64 * 1024, _options.MaxTileBytes);
        if (_options.Cache is not null)
        {
            UnmanagedByteBuffer? cached = await _options.Cache
                .TryReadAsync(_cacheNamespace, key, maxBytes, ct)
                .ConfigureAwait(false);
            if (cached is not null)
            {
                return cached;
            }
        }

        if (_options.OfflineOnly)
        {
            return null;
        }

        string url = FormatTileUrl(key);
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (!OperatingSystem.IsBrowser() && !string.IsNullOrWhiteSpace(_options.UserAgent))
            {
                _ = request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
            }

            if (_options.Headers is not null)
            {
                foreach (KeyValuePair<string, string> header in _options.Headers)
                {
                    _ = request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            long? contentLength = response.Content.Headers.ContentLength;
            if (contentLength.HasValue && (contentLength.Value <= 0 || contentLength.Value > maxBytes))
            {
                return null;
            }

            int initialCap = contentLength.HasValue
                ? (int)Math.Min(contentLength.Value, maxBytes)
                : ChunkSize;
            var buffer = new UnmanagedByteBuffer(initialCap);
            byte[] chunk = ArrayPool<byte>.Shared.Rent(ChunkSize);
            try
            {
                await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                while (true)
                {
                    int read = await stream.ReadAsync(chunk.AsMemory(0, ChunkSize), ct).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    if (!buffer.TryAppend(chunk.AsSpan(0, read), maxBytes))
                    {
                        buffer.Dispose();
                        return null;
                    }
                }

                if (buffer.Length == 0 || !HasValidRasterImageMagic(buffer.WrittenSpan))
                {
                    buffer.Dispose();
                    return null;
                }

                _options.Cache?.TryWrite(_cacheNamespace, key, buffer.WrittenSpan);
                return buffer;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                buffer.Dispose();
                throw;
            }
            catch
            {
                buffer.Dispose();
                return null;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Verifies PNG, JPEG, or WebP magic bytes so HTML/JSON error pages never poison the tile cache.</summary>
    internal static bool HasValidRasterImageMagic(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return false;
        }

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
        {
            return true;
        }

        // JPEG: FF D8 FF
        if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            return true;
        }

        // WebP: RIFF....WEBP
        if (data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
            data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
        {
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_disposeClient)
        {
            _httpClient.Dispose();
        }
    }
}
