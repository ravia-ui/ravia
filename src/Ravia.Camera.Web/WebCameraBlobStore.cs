using System.Globalization;

namespace Ravia.Camera.Web;

/// <summary>
/// Bounded FIFO store backing <c>ravia-camera-blob://&lt;id&gt;.{jpg,webm}</c> virtual URIs,
/// revoking the oldest browser <c>blob:</c> object URL whenever <see cref="MaxRetainedBlobs"/> is exceeded.
/// </summary>
public sealed class WebCameraBlobStore : IWebCameraBlobStore
{
    /// <summary>URI scheme prefix for browser-captured camera artifacts.</summary>
    public const string SchemePrefix = "ravia-camera-blob://";

    private readonly IWebCameraInterop _interop;
    private readonly int _maxRetainedBlobs;
    private readonly LinkedList<BlobEntry> _fifo = new();
    private readonly Dictionary<string, LinkedListNode<BlobEntry>> _byUri = new(StringComparer.Ordinal);
    private long _nextId;
    private bool _disposed;

    /// <summary>Creates a bounded blob store backed by <paramref name="interop"/>.</summary>
    public WebCameraBlobStore(IWebCameraInterop interop, int maxRetainedBlobs = 16)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _maxRetainedBlobs = Math.Clamp(maxRetainedBlobs, 1, 256);
    }

    /// <inheritdoc />
    public int RetainedCount => _byUri.Count;

    /// <inheritdoc />
    public int MaxRetainedBlobs => _maxRetainedBlobs;

    internal string AllocateBlobId(string extension)
    {
        long id = Interlocked.Increment(ref _nextId);
        return string.Create(CultureInfo.InvariantCulture, $"capture-{id}{extension}");
    }

    internal string Register(string blobId, string objectUrl)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string virtualUri = SchemePrefix + blobId;
        if (_byUri.TryGetValue(virtualUri, out LinkedListNode<BlobEntry>? existing))
        {
            _fifo.Remove(existing);
            _ = _byUri.Remove(virtualUri);
        }

        while (_fifo.Count >= _maxRetainedBlobs && _fifo.First is LinkedListNode<BlobEntry> oldest)
        {
            _fifo.RemoveFirst();
            _ = _byUri.Remove(oldest.Value.VirtualUri);
            _interop.RevokeBlob(oldest.Value.BlobId);
        }

        var entry = new BlobEntry(virtualUri, blobId, objectUrl);
        LinkedListNode<BlobEntry> node = _fifo.AddLast(entry);
        _byUri[virtualUri] = node;
        return virtualUri;
    }

    /// <inheritdoc />
    public bool TryGetObjectUrl(string virtualUri, out string? objectUrl)
    {
        if (!string.IsNullOrEmpty(virtualUri) && _byUri.TryGetValue(virtualUri, out LinkedListNode<BlobEntry>? node))
        {
            objectUrl = node.Value.ObjectUrl;
            return true;
        }

        objectUrl = null;
        return false;
    }

    /// <inheritdoc />
    public ValueTask<byte[]?> ReadBytesAsync(string virtualUri, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(virtualUri) || !_byUri.TryGetValue(virtualUri, out LinkedListNode<BlobEntry>? node))
        {
            return ValueTask.FromResult<byte[]?>(null);
        }

        return _interop.ReadBlobBytesAsync(node.Value.BlobId, ct);
    }

    /// <inheritdoc />
    public bool Download(string virtualUri, string? fileName = null)
    {
        if (string.IsNullOrEmpty(virtualUri) || !_byUri.TryGetValue(virtualUri, out LinkedListNode<BlobEntry>? node))
        {
            return false;
        }

        return _interop.DownloadBlob(node.Value.BlobId, string.IsNullOrWhiteSpace(fileName) ? node.Value.BlobId : fileName);
    }

    /// <inheritdoc />
    public void Revoke(string virtualUri)
    {
        if (string.IsNullOrEmpty(virtualUri) || !_byUri.TryGetValue(virtualUri, out LinkedListNode<BlobEntry>? node))
        {
            return;
        }

        _fifo.Remove(node);
        _ = _byUri.Remove(virtualUri);
        _interop.RevokeBlob(node.Value.BlobId);
    }

    /// <inheritdoc />
    public void RevokeAll()
    {
        while (_fifo.First is LinkedListNode<BlobEntry> first)
        {
            _fifo.RemoveFirst();
            _ = _byUri.Remove(first.Value.VirtualUri);
            _interop.RevokeBlob(first.Value.BlobId);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RevokeAll();
    }

    private readonly record struct BlobEntry(string VirtualUri, string BlobId, string ObjectUrl);
}
