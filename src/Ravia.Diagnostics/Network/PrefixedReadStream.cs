using System.Net;
using System.Net.Http.Headers;

namespace Ravia.Diagnostics;

/// <summary>
/// Non-throwing stream splicing an already-peeked prefix ahead of an unread inner HTTP response stream
/// so chunked or multi-megabyte responses stream transparently to callers without <c>LoadIntoBufferAsync</c>.
/// Uses atomic <see cref="Interlocked.Exchange(ref int, int)"/> for thread-safe idempotent disposal.
/// </summary>
internal sealed class PrefixedReadStream : Stream
{
    private readonly byte[] _prefix;
    private readonly int _prefixLength;
    private readonly Stream _inner;
    private readonly HttpContent _originalContent;
    private int _prefixOffset;
    private int _disposed;

    public PrefixedReadStream(byte[] prefix, int prefixLength, Stream inner, HttpContent originalContent)
    {
        _prefix = prefix;
        _prefixLength = prefixLength;
        _inner = inner;
        _originalContent = originalContent;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() => _inner.Flush();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_prefixOffset < _prefixLength)
        {
            int avail = _prefixLength - _prefixOffset;
            int copy = Math.Min(avail, count);
            Buffer.BlockCopy(_prefix, _prefixOffset, buffer, offset, copy);
            _prefixOffset += copy;
            return copy;
        }

        return _inner.Read(buffer, offset, count);
    }

    public override int Read(Span<byte> buffer)
    {
        if (_prefixOffset < _prefixLength)
        {
            int avail = _prefixLength - _prefixOffset;
            int copy = Math.Min(avail, buffer.Length);
            _prefix.AsSpan(_prefixOffset, copy).CopyTo(buffer);
            _prefixOffset += copy;
            return copy;
        }

        return _inner.Read(buffer);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_prefixOffset < _prefixLength)
        {
            int avail = _prefixLength - _prefixOffset;
            int copy = Math.Min(avail, buffer.Length);
            _prefix.AsSpan(_prefixOffset, copy).CopyTo(buffer.Span);
            _prefixOffset += copy;
            return ValueTask.FromResult(copy);
        }

        return _inner.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && disposing)
        {
            _inner.Dispose();
            _originalContent.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            await _inner.DisposeAsync().ConfigureAwait(false);
            _originalContent.Dispose();
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// <see cref="HttpContent"/> wrapper exposing <see cref="PrefixedReadStream"/> consistently across both
/// synchronous (<c>ReadAsStream()</c>) and asynchronous (<c>ReadAsStreamAsync()</c> / <c>CopyToAsync()</c>) APIs.
/// </summary>
internal sealed class PrefixedStreamContent : HttpContent
{
    private readonly PrefixedReadStream _stream;
    private readonly long? _contentLength;

    public PrefixedStreamContent(PrefixedReadStream stream, HttpContentHeaders originalHeaders)
    {
        _stream = stream;
        _contentLength = originalHeaders.ContentLength;
        foreach (KeyValuePair<string, IEnumerable<string>> header in originalHeaders)
        {
            _ = Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        _stream.CopyToAsync(stream);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken) =>
        _stream.CopyToAsync(stream, cancellationToken);

    protected override Stream CreateContentReadStream(CancellationToken cancellationToken) => _stream;

    protected override Task<Stream> CreateContentReadStreamAsync() =>
        Task.FromResult<Stream>(_stream);

    protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(_stream);

    protected override bool TryComputeLength(out long length)
    {
        if (_contentLength.HasValue)
        {
            length = _contentLength.Value;
            return true;
        }

        length = 0L;
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stream.Dispose();
        }

        base.Dispose(disposing);
    }
}
