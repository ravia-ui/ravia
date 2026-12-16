using System.Text.Json;

namespace Ravia.Camera.Web;

/// <summary>
/// Browser <see cref="ICameraService"/> backed by <see cref="IWebCameraInterop"/> and a bounded
/// <see cref="WebCameraBlobStore"/>. Device enumeration parses <see cref="CameraDeviceTable"/> rows
/// and caches the array so <see cref="GetAvailableDevices"/> allocates <c>0 B</c> per frame.
/// </summary>
public sealed class BrowserCameraService : ICameraService, IDisposable
{
    private readonly IWebCameraInterop _interop;
    private readonly bool _ownsInterop;
    private readonly WebCameraOptions _options;
    private readonly WebCameraBlobStore _blobStore;
    private readonly Dictionary<int, BrowserCameraSession> _sessions = [];
    private readonly List<BrowserCameraSession> _sessionScratch = [];

    private CameraDeviceInfo[] _cachedDevices = [];
    private int _nextSessionId;
    private bool _disposed;

    /// <summary>Creates a browser camera service backed by <paramref name="interop"/>.</summary>
    public BrowserCameraService(
        IWebCameraInterop interop,
        WebCameraOptions? options = null,
        bool ownsInterop = false)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _ownsInterop = ownsInterop;
        _options = options ?? new WebCameraOptions();
        _blobStore = new WebCameraBlobStore(interop, _options.MaxRetainedBlobs);

        _interop.RegisterCallbacks(OnSessionEvent, OnBarcodeDetected, OnRecordingStopped);
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <summary>Bounded FIFO blob store retaining captured browser photos and video recordings.</summary>
    public IWebCameraBlobStore BlobStore => _blobStore;

    internal WebCameraBlobStore InternalBlobStore => _blobStore;

    internal WebCameraOptions Options => _options;

    /// <summary>Registers or clears the demand-frame wakeup callback invoked after async JS camera events.</summary>
    public void SetAfterEventCallback(Action? onAfterEvent) => _interop.SetAfterEventCallback(onAfterEvent);

    /// <summary>Asynchronously refreshes the cached browser camera device table via <c>navigator.mediaDevices.enumerateDevices()</c>.</summary>
    public async ValueTask<IReadOnlyList<CameraDeviceInfo>> RefreshDevicesAsync(CancellationToken ct = default)
    {
        if (!_interop.IsSupported)
        {
            _cachedDevices = [];
            return _cachedDevices;
        }

        string table = await _interop.EnumerateDevicesAsync(ct).ConfigureAwait(true);
        _cachedDevices = CameraDeviceTable.Parse(table);
        return _cachedDevices;
    }

    /// <inheritdoc />
    public IReadOnlyList<CameraDeviceInfo> GetAvailableDevices() => _cachedDevices;

    /// <inheritdoc />
    public ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = externalTextures;
        int sessionId = Interlocked.Increment(ref _nextSessionId);
        var session = new BrowserCameraSession(this, _interop, sessionId, options);
        _sessions[sessionId] = session;
        return session;
    }

    internal void UnregisterSession(int sessionId) => _ = _sessions.Remove(sessionId);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sessionScratch.Clear();
        foreach (BrowserCameraSession s in _sessions.Values)
        {
            _sessionScratch.Add(s);
        }

        for (int i = 0; i < _sessionScratch.Count; i++)
        {
            _sessionScratch[i].Dispose();
        }

        _sessionScratch.Clear();
        _sessions.Clear();
        _blobStore.Dispose();
        if (_ownsInterop)
        {
            _interop.Dispose();
        }
    }

    private void OnSessionEvent(int sessionId, int eventKind, int detailCode)
    {
        if (!_disposed && _sessions.TryGetValue(sessionId, out BrowserCameraSession? session))
        {
            session.OnInteropSessionEvent(eventKind, detailCode);
        }
    }

    private void OnBarcodeDetected(int sessionId, int formatMask, string rawValue)
    {
        if (!_disposed && _sessions.TryGetValue(sessionId, out BrowserCameraSession? session))
        {
            session.OnInteropBarcodeDetected(unchecked((uint)formatMask), rawValue);
        }
    }

    private void OnRecordingStopped(int sessionId, int stopReasonCode, string payloadJson)
    {
        if (!_disposed && _sessions.TryGetValue(sessionId, out BrowserCameraSession? session))
        {
            session.OnInteropRecordingStopped(stopReasonCode, payloadJson);
            return;
        }

        RevokeOrphanedRecordingBlob(payloadJson);
    }

    private void RevokeOrphanedRecordingBlob(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("blobId", out JsonElement bEl) &&
                bEl.ValueKind == JsonValueKind.String &&
                bEl.GetString() is { Length: > 0 } blobId)
            {
                _interop.RevokeBlob(blobId);
            }
        }
        catch
        {
            // Best-effort cleanup for late callback after disposal/session removal.
        }
    }
}
