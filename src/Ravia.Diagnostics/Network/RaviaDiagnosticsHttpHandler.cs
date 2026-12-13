using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using Ravia.Host;

namespace Ravia.Diagnostics;

/// <summary>
/// Configuration for <see cref="RaviaDiagnosticsHttpHandler"/> controlling ring-buffer retention,
/// secret redaction, and opt-in truncated textual body previews.
/// </summary>
public sealed record NetworkInspectorOptions
{
    /// <summary>Default maximum number of HTTP records retained in the ring buffer (<c>256</c>).</summary>
    public const int DefaultMaxEntries = 256;

    /// <summary>Maximum number of HTTP records retained in the ring buffer (default <c>256</c>).</summary>
    public int MaxEntries { get; init; } = DefaultMaxEntries;

    /// <summary>When <c>true</c>, captures truncated UTF-8 previews for non-streaming textual request/response payloads (default <c>false</c>).</summary>
    public bool CaptureBodyPreview { get; init; }

    /// <summary>Maximum number of bytes captured for a textual body preview before truncating (default <c>4096</c>).</summary>
    public int MaxBodyPreviewBytes { get; init; } = 4096;

    /// <summary>Redacts sensitive request and response headers (default <c>true</c>).</summary>
    public bool RedactSensitiveHeaders { get; init; } = true;

    /// <summary>Redacts sensitive URI query parameters, <c>#fragment</c> parameters, and form-urlencoded fields (default <c>true</c>).</summary>
    public bool RedactSensitiveQueryParams { get; init; } = true;

    /// <summary>Optional additional header names (case-insensitive) to redact.</summary>
    public IReadOnlyList<string>? AdditionalRedactedHeaders { get; init; }
}

/// <summary>
/// Thread-safe bounded ring buffer storing redacted <see cref="DiagnosticsHttpRecord"/> captures
/// for both <c>network.getRequests</c> JSON-RPC queries and the zero-GC on-device Dev Menu drawer.
/// </summary>
public sealed class RaviaDiagnosticsNetworkStore
{
    /// <summary>Process-wide default store used by <see cref="RaviaDiagnosticsRegistry.WrapHttpHandler"/> and <see cref="RaviaDiagnosticsAgent"/>.</summary>
    public static RaviaDiagnosticsNetworkStore Default { get; } = new();

    private readonly Lock _lock = new();
    private DiagnosticsHttpRecord?[] _ring;
    private int _writeIndex;
    private int _count;
    private long _nextSequence;
    private long _totalCapturedCount;

    /// <summary>Creates a new bounded network capture store with the specified <paramref name="capacity"/>.</summary>
    public RaviaDiagnosticsNetworkStore(int capacity = NetworkInspectorOptions.DefaultMaxEntries)
    {
        int clamped = Math.Clamp(capacity, 1, 4096);
        _ring = new DiagnosticsHttpRecord?[clamped];
    }

    /// <summary>Maximum number of entries retained in this store.</summary>
    public int Capacity
    {
        get
        {
            lock (_lock)
            {
                return _ring.Length;
            }
        }
    }

    /// <summary>Total number of HTTP requests captured since startup or the last <see cref="Clear"/>.</summary>
    public long TotalCapturedCount
    {
        get
        {
            lock (_lock)
            {
                return _totalCapturedCount;
            }
        }
    }

    /// <summary>
    /// Resizes the ring buffer capacity (clamped to <c>1..4096</c>), retaining the newest existing entries in chronological order.
    /// </summary>
    public void SetCapacity(int capacity)
    {
        int clamped = Math.Clamp(capacity, 1, 4096);
        lock (_lock)
        {
            if (clamped == _ring.Length)
            {
                return;
            }

            var nextRing = new DiagnosticsHttpRecord?[clamped];
            int keep = Math.Min(_count, clamped);
            if (keep > 0)
            {
                int oldCap = _ring.Length;
                int firstKeepOffset = _count - keep;
                int oldest = (_writeIndex - _count + oldCap) % oldCap;
                for (int i = 0; i < keep; i++)
                {
                    nextRing[i] = _ring[(oldest + firstKeepOffset + i) % oldCap];
                }
            }

            _ring = nextRing;
            _count = keep;
            _writeIndex = keep % clamped;
        }
    }

    /// <summary>Appends a captured HTTP record, assigning the next monotonic sequence number.</summary>
    internal DiagnosticsHttpRecord Append(DiagnosticsHttpRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_lock)
        {
            long seq = ++_nextSequence;
            DiagnosticsHttpRecord stamped = record with { Sequence = seq };
            _ring[_writeIndex] = stamped;
            _writeIndex = (_writeIndex + 1) % _ring.Length;
            if (_count < _ring.Length)
            {
                _count++;
            }

            _totalCapturedCount++;
            return stamped;
        }
    }

    /// <summary>Returns a thread-safe chronological snapshot of captured requests matching <paramref name="limit"/> and <paramref name="sinceSequence"/>.</summary>
    public DiagnosticsNetworkSnapshot GetSnapshot(int limit = 100, long sinceSequence = 0)
    {
        DiagnosticsHttpRecord[] items;
        long latestSeq;
        long totalCaptured;

        lock (_lock)
        {
            int cap = _ring.Length;
            int clampedLimit = Math.Clamp(limit <= 0 ? 100 : limit, 1, cap);
            latestSeq = _nextSequence;
            totalCaptured = _totalCapturedCount;
            if (_count == 0)
            {
                items = Array.Empty<DiagnosticsHttpRecord>();
            }
            else
            {
                int oldest = (_writeIndex - _count + cap) % cap;
                int matching = 0;
                for (int i = 0; i < _count; i++)
                {
                    DiagnosticsHttpRecord? rec = _ring[(oldest + i) % cap];
                    if (rec is not null && rec.Sequence > sinceSequence)
                    {
                        matching++;
                    }
                }

                if (matching == 0)
                {
                    items = Array.Empty<DiagnosticsHttpRecord>();
                }
                else
                {
                    int take = Math.Min(matching, clampedLimit);
                    int skip = matching - take;
                    items = new DiagnosticsHttpRecord[take];
                    int dst = 0;
                    for (int i = 0; i < _count && dst < take; i++)
                    {
                        DiagnosticsHttpRecord? rec = _ring[(oldest + i) % cap];
                        if (rec is null || rec.Sequence <= sinceSequence)
                        {
                            continue;
                        }

                        if (skip > 0)
                        {
                            skip--;
                            continue;
                        }

                        items[dst++] = rec;
                    }
                }
            }
        }

        return new DiagnosticsNetworkSnapshot
        {
            LatestSequence = latestSeq,
            TotalCapturedCount = totalCaptured,
            Requests = items,
        };
    }

    /// <summary>
    /// Copies up to <paramref name="destination"/>.Length most recent records (newest first) with <c>0 B</c> GC allocation
    /// for in-engine Debug Dev Menu rendering.
    /// </summary>
    public int CopyLatestZeroGc(Span<DiagnosticsHttpRecord?> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        lock (_lock)
        {
            if (_count == 0)
            {
                return 0;
            }

            int cap = _ring.Length;
            int take = Math.Min(_count, destination.Length);
            for (int i = 0; i < take; i++)
            {
                int idx = (_writeIndex - 1 - i + cap) % cap;
                destination[i] = _ring[idx];
            }

            return take;
        }
    }

    /// <summary>Clears all buffered HTTP captures while preserving monotonic sequence numbering.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_ring, 0, _ring.Length);
            _writeIndex = 0;
            _count = 0;
            _totalCapturedCount = 0;
        }
    }
}

/// <summary>
/// Debug-only <see cref="DelegatingHandler"/> recording redacted <see cref="HttpClient"/> traffic into
/// <see cref="RaviaDiagnosticsNetworkStore"/> without ever throwing on chunked/large response streams,
/// blocking SSE/NDJSON streams, or consuming one-shot upload streams. Compiles out to <c>0 B</c> overhead
/// when <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is <c>false</c>.
/// </summary>
public sealed class RaviaDiagnosticsHttpHandler : DelegatingHandler
{
    private readonly NetworkInspectorOptions _options;
    private readonly RaviaDiagnosticsNetworkStore _store;

    /// <summary>Creates a <see cref="RaviaDiagnosticsHttpHandler"/> wrapping <paramref name="innerHandler"/>.</summary>
    public RaviaDiagnosticsHttpHandler(
        HttpMessageHandler innerHandler,
        NetworkInspectorOptions? options = null,
        RaviaDiagnosticsNetworkStore? store = null)
        : base(innerHandler)
    {
        ArgumentNullException.ThrowIfNull(innerHandler);
        _options = options ?? new NetworkInspectorOptions();
        _store = store ?? RaviaDiagnosticsNetworkStore.Default;
        if (options is not null && (store is null || options.MaxEntries != NetworkInspectorOptions.DefaultMaxEntries))
        {
            _store.SetCapacity(options.MaxEntries);
        }
    }

    /// <summary>
    /// Wraps <paramref name="inner"/> with a <see cref="RaviaDiagnosticsHttpHandler"/> when
    /// <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is <c>true</c>; otherwise returns <paramref name="inner"/> directly.
    /// </summary>
    public static HttpMessageHandler WrapIfSupported(
        HttpMessageHandler inner,
        NetworkInspectorOptions? options = null,
        RaviaDiagnosticsNetworkStore? store = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return RaviaDiagnosticsRegistry.IsSupported
            ? new RaviaDiagnosticsHttpHandler(inner, options, store)
            : inner;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (!RaviaDiagnosticsRegistry.IsSupported)
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        long startTs = Stopwatch.GetTimestamp();
        string method = request.Method.Method;
        RaviaDiagnosticsHttpRedactor.SanitizeUri(
            request.RequestUri,
            _options.RedactSensitiveQueryParams,
            out string sanitizedUrl,
            out string displayPath);

        DiagnosticsHttpHeader[] reqHeaders = RaviaDiagnosticsHttpRedactor.CollectHeaders(
            request.Headers,
            request.Content?.Headers,
            _options);
        long reqBytes = request.Content?.Headers.ContentLength ?? 0L;
        string? reqBodyPreview = null;
        bool bodyTruncated = false;

        if (_options.CaptureBodyPreview && request.Content is not null)
        {
            (reqBodyPreview, long observedReqBytes, bool reqTrunc) = await TryPeekRewindableRequestBodyAsync(
                request.Content,
                _options,
                cancellationToken).ConfigureAwait(false);
            if (observedReqBytes > reqBytes)
            {
                reqBytes = observedReqBytes;
            }

            bodyTruncated |= reqTrunc;
        }

        HttpResponseMessage? response = null;
        try
        {
            response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            double durationMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
            DiagnosticsHttpHeader[] respHeaders = RaviaDiagnosticsHttpRedactor.CollectHeaders(
                response.Headers,
                response.Content?.Headers,
                _options);
            long respBytes = response.Content?.Headers.ContentLength ?? 0L;
            string? respBodyPreview = null;

            if (_options.CaptureBodyPreview &&
                response.Content is not null &&
                RaviaDiagnosticsHttpRedactor.IsTextualContentType(response.Content.Headers.ContentType))
            {
                (respBodyPreview, long peekedBytes, bool respTrunc) = await PeekAndRewrapResponseBodyAsync(
                    response,
                    _options,
                    cancellationToken).ConfigureAwait(false);
                if (respBytes <= 0L && peekedBytes > 0L)
                {
                    respBytes = peekedBytes;
                }

                bodyTruncated |= respTrunc;
            }

            _store.Append(new DiagnosticsHttpRecord
            {
                Method = method,
                Url = sanitizedUrl,
                DisplayPath = displayPath,
                StatusCode = (int)response.StatusCode,
                IsSuccess = response.IsSuccessStatusCode,
                DurationMs = durationMs,
                RequestBytes = reqBytes,
                ResponseBytes = respBytes,
                RequestHeaders = reqHeaders,
                ResponseHeaders = respHeaders,
                RequestBodyPreview = reqBodyPreview,
                ResponseBodyPreview = respBodyPreview,
                BodyTruncated = bodyTruncated,
                Error = null,
                StartedAtUtc = startedAt,
            });

            return response;
        }
        catch (Exception ex)
        {
            response?.Dispose();
            double durationMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
            _store.Append(new DiagnosticsHttpRecord
            {
                Method = method,
                Url = sanitizedUrl,
                DisplayPath = displayPath,
                StatusCode = 0,
                IsSuccess = false,
                DurationMs = durationMs,
                RequestBytes = reqBytes,
                ResponseBytes = 0L,
                RequestHeaders = reqHeaders,
                ResponseHeaders = Array.Empty<DiagnosticsHttpHeader>(),
                RequestBodyPreview = reqBodyPreview,
                ResponseBodyPreview = null,
                BodyTruncated = bodyTruncated,
                Error = ex.Message,
                StartedAtUtc = startedAt,
            });
            throw;
        }
    }

    private static async Task<(string? Preview, long ObservedBytes, bool Truncated)> TryPeekRewindableRequestBodyAsync(
        HttpContent content,
        NetworkInspectorOptions options,
        CancellationToken ct)
    {
        if (!RaviaDiagnosticsHttpRedactor.IsTextualContentType(content.Headers.ContentType))
        {
            return (null, 0L, false);
        }

        int maxBytes = Math.Clamp(options.MaxBodyPreviewBytes, 64, 65_536);

        if (content is ByteArrayContent)
        {
            byte[] allBytes = await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            bool truncated = allBytes.Length > maxBytes;
            int take = Math.Min(allBytes.Length, maxBytes);
            string text = DecodeAndSanitizePreview(allBytes.AsSpan(0, take), content.Headers.ContentType, options);
            return (text, allBytes.Length, truncated);
        }

        try
        {
            Stream stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            if (!stream.CanSeek || stream.Position != 0L)
            {
                return (null, 0L, false);
            }

            byte[] buffer = new byte[maxBytes + 1];
            int totalRead = await ReadUpToAsync(stream, buffer, ct).ConfigureAwait(false);
            stream.Position = 0L;
            bool truncated = totalRead > maxBytes;
            int take = Math.Min(totalRead, maxBytes);
            string text = DecodeAndSanitizePreview(buffer.AsSpan(0, take), content.Headers.ContentType, options);
            return (text, stream.Length, truncated);
        }
        catch
        {
            return (null, 0L, false);
        }
    }

    private static async Task<(string? Preview, long PeekedBytes, bool Truncated)> PeekAndRewrapResponseBodyAsync(
        HttpResponseMessage response,
        NetworkInspectorOptions options,
        CancellationToken ct)
    {
        HttpContent originalContent = response.Content;
        int maxBytes = Math.Clamp(options.MaxBodyPreviewBytes, 64, 65_536);

        Stream innerStream = await originalContent.ReadAsStreamAsync(ct).ConfigureAwait(false);
        byte[] peekBuffer = new byte[maxBytes + 1];
        int bytesRead = await ReadUpToAsync(innerStream, peekBuffer, ct).ConfigureAwait(false);

        bool truncated = bytesRead > maxBytes;
        int take = Math.Min(bytesRead, maxBytes);
        string preview = DecodeAndSanitizePreview(peekBuffer.AsSpan(0, take), originalContent.Headers.ContentType, options);

        var prefixedStream = new PrefixedReadStream(peekBuffer, bytesRead, innerStream, originalContent);
        var wrappedContent = new PrefixedStreamContent(prefixedStream, originalContent.Headers);
        response.Content = wrappedContent;

        return (preview, bytesRead, truncated);
    }

    private static string DecodeAndSanitizePreview(
        ReadOnlySpan<byte> utf8,
        MediaTypeHeaderValue? contentType,
        NetworkInspectorOptions options)
    {
        string text = Encoding.UTF8.GetString(utf8);
        if (options.RedactSensitiveQueryParams && RaviaDiagnosticsHttpRedactor.IsFormUrlEncoded(contentType))
        {
            return RaviaDiagnosticsHttpRedactor.RedactKeyValuePairs(text.AsSpan());
        }

        return text;
    }

    private static async Task<int> ReadUpToAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            offset += n;
        }

        return offset;
    }
}
