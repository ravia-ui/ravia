using System.Buffers;
using System.Net.Http;

namespace Ravia.Host;

/// <summary>
/// Lazy, zero-LOH HTTP(S) image fetcher streaming responses via <see cref="HttpCompletionOption.ResponseHeadersRead"/>
/// and 16 KiB <see cref="ArrayPool{T}"/> chunks directly into <see cref="UnmanagedByteBuffer"/>,
/// backed by a bounded <see cref="ImageDiskCache"/>.
/// </summary>
public sealed class HttpImageFetcher : IImageFetcher, IDisposable
{
    private const int ChunkSize = 16 * 1024;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private readonly ImageDiskCache? _diskCache;

    /// <summary>Creates a default <see cref="HttpImageFetcher"/> backed by a 64 MiB <see cref="ImageDiskCache"/>.</summary>
    public static HttpImageFetcher CreateDefault() => new(new ImageDiskCache());

    /// <summary>Creates an <see cref="HttpImageFetcher"/> with an optional custom <see cref="HttpMessageHandler"/> for offline tests.</summary>
    public HttpImageFetcher(
        ImageDiskCache? diskCache = null,
        HttpMessageHandler? handler = null,
        TimeSpan? timeout = null)
    {
        _diskCache = diskCache;
        if (handler is not null)
        {
            _httpClient = new HttpClient(handler, disposeHandler: false);
            _ownsClient = true;
        }
        else
        {
            var sockets = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                MaxAutomaticRedirections = 5,
                AutomaticDecompression = System.Net.DecompressionMethods.None,
            };
            _httpClient = new HttpClient(sockets, disposeHandler: true);
            _ownsClient = true;
        }

        _httpClient.Timeout = timeout ?? TimeSpan.FromSeconds(15);
    }

    /// <inheritdoc />
    public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
    {
        if (source.Kind != ImageSourceKind.Uri || string.IsNullOrWhiteSpace(source.Location))
        {
            return null;
        }

        if (!Uri.TryCreate(source.Location, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        if (_diskCache is not null)
        {
            UnmanagedByteBuffer? cached = await _diskCache.TryReadAsync(source.Location, maxBytes, ct).ConfigureAwait(false);
            if (cached is not null)
            {
                return cached;
            }
        }

        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct)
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

                if (buffer.Length == 0)
                {
                    buffer.Dispose();
                    return null;
                }

                _diskCache?.TryWrite(source.Location, buffer.WrittenSpan);
                return buffer;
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
        catch
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }
}
