using System.Globalization;
using System.Text;

namespace Ravia.Camera.Web;

/// <summary>
/// Headless, deterministic <see cref="IWebCameraInterop"/> test double simulating device enumeration,
/// <c>getUserMedia</c> streams, preview <c>srcObject</c> binding, torch control, still photo capture,
/// <c>MediaRecorder</c> video recording, <c>BarcodeDetector</c> events, and mobile track mute/end interruptions.
/// </summary>
public sealed class InMemoryWebCameraInterop : IWebCameraInterop
{
    private readonly List<CameraDeviceInfo> _devices =
    [
        new CameraDeviceInfo("web-back-0", "Back Wide Camera", CameraFacing.Back, HasTorch: true)
        {
            Lens = CameraLensKind.Wide,
            Equivalent35mmFocalLength = 26f,
        },
        new CameraDeviceInfo("web-front-1", "Front FaceTime Camera", CameraFacing.Front, HasTorch: false)
        {
            Lens = CameraLensKind.Wide,
            Equivalent35mmFocalLength = 24f,
        },
    ];

    private readonly Dictionary<int, SessionRecord> _sessions = [];
    private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);
    private readonly List<string> _revokedBlobIds = [];
    private readonly List<string> _downloadedBlobIds = [];

    private Action? _onAfterEvent;
    private Action<int, int, int>? _onSessionEvent;
    private Action<int, int, string>? _onBarcodeDetected;
    private Action<int, int, string>? _onRecordingStopped;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public bool IsBarcodeDetectorSupported { get; set; } = true;

    /// <summary>State returned by <see cref="StartSessionAsync"/> (set to <see cref="CameraState.PermissionDenied"/> to test denial).</summary>
    public CameraState NextStartState { get; set; } = CameraState.Running;

    /// <summary>Status returned by <see cref="StartRecordingAsync"/> (default <see cref="CameraCaptureStatus.Succeeded"/>).</summary>
    public CameraCaptureStatus NextRecordingStartStatus { get; set; } = CameraCaptureStatus.Succeeded;

    /// <summary>Number of active camera sessions.</summary>
    public int ActiveSessionCount => _sessions.Count;

    /// <summary>Number of preview DOM elements currently attached via <c>srcObject</c>.</summary>
    public int AttachedPreviewCount
    {
        get
        {
            int count = 0;
            foreach (SessionRecord s in _sessions.Values)
            {
                if (s.AttachedCompId.HasValue)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Blob IDs revoked via <see cref="RevokeBlob"/>.</summary>
    public IReadOnlyList<string> RevokedBlobIds => _revokedBlobIds;

    /// <summary>Blob IDs downloaded via <see cref="DownloadBlob"/>.</summary>
    public IReadOnlyList<string> DownloadedBlobIds => _downloadedBlobIds;

    /// <summary>Replaces the simulated camera device list.</summary>
    public void SetDevices(IEnumerable<CameraDeviceInfo> devices)
    {
        _devices.Clear();
        _devices.AddRange(devices);
    }

    /// <summary>Returns the currently bound DOM `(componentId, surfaceKey)` for <paramref name="sessionId"/>, or <c>null</c>.</summary>
    public (uint ComponentId, uint SurfaceKey)? GetAttachedPreview(int sessionId) =>
        _sessions.TryGetValue(sessionId, out SessionRecord? rec) && rec.AttachedCompId.HasValue
            ? (rec.AttachedCompId.Value, rec.AttachedSurfaceKey)
            : null;

    /// <summary>Returns whether <paramref name="sessionId"/> is currently recording with audio enabled.</summary>
    public bool? GetRecordingIncludeAudio(int sessionId) =>
        _sessions.TryGetValue(sessionId, out SessionRecord? rec) && rec.RecordingBlobId is not null
            ? rec.RecordingIncludeAudio
            : null;

    /// <summary>Simulates a decoded barcode on <paramref name="sessionId"/>.</summary>
    public void SimulateBarcode(int sessionId, BarcodeFormat format, string rawValue)
    {
        if (!_sessions.ContainsKey(sessionId))
        {
            return;
        }

        _onBarcodeDetected?.Invoke(sessionId, unchecked((int)(uint)format), rawValue);
        _onAfterEvent?.Invoke();
    }

    /// <summary>Simulates a mobile browser track mute/unmute/end interruption on <paramref name="sessionId"/>.</summary>
    public void SimulateTrackEvent(int sessionId, int webCameraEventKind)
    {
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? rec))
        {
            return;
        }

        if ((webCameraEventKind == WebCameraEvents.TrackMuted || webCameraEventKind == WebCameraEvents.TrackEnded) &&
            rec.RecordingBlobId is not null)
        {
            CompleteRecording(sessionId, rec, CameraRecordingStopReason.Interrupted, 1_500);
        }

        int detail = webCameraEventKind switch
        {
            WebCameraEvents.TrackMuted => (int)CameraState.Paused,
            WebCameraEvents.TrackUnmuted => (int)CameraState.Running,
            WebCameraEvents.TrackEnded => (int)CameraState.Faulted,
            _ => (int)CameraState.Idle,
        };
        _onSessionEvent?.Invoke(sessionId, webCameraEventKind, detail);
        _onAfterEvent?.Invoke();
    }

    /// <summary>Simulates reaching <c>MaxDuration</c> or <c>MaxFileSizeBytes</c> during an active recording.</summary>
    public void SimulateRecordingLimitReached(int sessionId, CameraRecordingStopReason reason, int durationMs = 5_000)
    {
        if (_sessions.TryGetValue(sessionId, out SessionRecord? rec) && rec.RecordingBlobId is not null)
        {
            CompleteRecording(sessionId, rec, reason, durationMs);
        }
    }

    /// <summary>Simulates a late <c>MediaRecorder.onstop</c> callback arriving after session disposal.</summary>
    public void SimulateLateRecordingStopped(int sessionId, string blobId)
    {
        _blobs[blobId] = [0x1A, 0x45, 0xDF, 0xA3];
        string payload = string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"status\":0,\"blobId\":\"{blobId}\",\"url\":\"blob:https://ravia.local/{blobId}\",\"durationMs\":100,\"stopReason\":4,\"bytes\":4}}");
        _onRecordingStopped?.Invoke(sessionId, (int)CameraRecordingStopReason.Interrupted, payload);
        _onAfterEvent?.Invoke();
    }

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent) => _onAfterEvent = onAfterEvent;

    /// <inheritdoc />
    public void RegisterCallbacks(
        Action<int, int, int> onSessionEvent,
        Action<int, int, string> onBarcodeDetected,
        Action<int, int, string> onRecordingStopped)
    {
        _onSessionEvent = onSessionEvent;
        _onBarcodeDetected = onBarcodeDetected;
        _onRecordingStopped = onRecordingStopped;
    }

    /// <inheritdoc />
    public ValueTask<string> EnumerateDevicesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsSupported || _devices.Count == 0)
        {
            return ValueTask.FromResult(string.Empty);
        }

        var sb = new StringBuilder();
        for (int i = 0; i < _devices.Count; i++)
        {
            if (i > 0)
            {
                _ = sb.Append('\n');
            }

            _ = sb.Append(CameraDeviceTable.FormatRow(_devices[i]));
        }

        return ValueTask.FromResult(sb.ToString());
    }

    /// <inheritdoc />
    public ValueTask<string> StartSessionAsync(
        int sessionId,
        CameraFacing facing,
        string? deviceId,
        int width,
        int height,
        uint barcodeMask,
        int barcodeIntervalMs,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = barcodeMask;
        _ = barcodeIntervalMs;
        if (!IsSupported)
        {
            return ValueTask.FromResult("{\"status\":5}");
        }

        if (NextStartState != CameraState.Running)
        {
            return ValueTask.FromResult(string.Create(CultureInfo.InvariantCulture, $"{{\"status\":{(int)NextStartState}}}"));
        }

        CameraDeviceInfo selected = SelectDevice(facing, deviceId);
        _sessions[sessionId] = new SessionRecord
        {
            DeviceId = selected.DeviceId,
            HasTorch = selected.HasTorch,
            Width = width > 0 ? width : 1280,
            Height = height > 0 ? height : 720,
        };

        string torchBool = selected.HasTorch ? "true" : "false";
        string json = string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"status\":2,\"deviceId\":\"{selected.DeviceId}\",\"hasTorch\":{torchBool},\"width\":{(width > 0 ? width : 1280)},\"height\":{(height > 0 ? height : 720)}}}");
        return ValueTask.FromResult(json);
    }

    /// <inheritdoc />
    public void AttachPreview(int sessionId, uint componentId, uint surfaceKey)
    {
        if (_sessions.TryGetValue(sessionId, out SessionRecord? rec))
        {
            rec.AttachedCompId = componentId;
            rec.AttachedSurfaceKey = surfaceKey;
        }
    }

    /// <inheritdoc />
    public void DetachPreview(int sessionId)
    {
        if (_sessions.TryGetValue(sessionId, out SessionRecord? rec))
        {
            rec.AttachedCompId = null;
            rec.AttachedSurfaceKey = 0;
        }
    }

    /// <inheritdoc />
    public bool SetTorch(int sessionId, bool enabled)
    {
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? rec) || !rec.HasTorch)
        {
            return false;
        }

        rec.TorchEnabled = enabled;
        return true;
    }

    /// <inheritdoc />
    public ValueTask<bool> SwitchDeviceAsync(
        int sessionId,
        string deviceId,
        int width,
        int height,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? rec) || rec.RecordingBlobId is not null)
        {
            return ValueTask.FromResult(false);
        }

        for (int i = 0; i < _devices.Count; i++)
        {
            if (string.Equals(_devices[i].DeviceId, deviceId, StringComparison.Ordinal))
            {
                rec.DeviceId = deviceId;
                rec.HasTorch = _devices[i].HasTorch;
                rec.Width = width > 0 ? width : rec.Width;
                rec.Height = height > 0 ? height : rec.Height;
                return ValueTask.FromResult(true);
            }
        }

        return ValueTask.FromResult(false);
    }

    /// <inheritdoc />
    public ValueTask<string> CapturePhotoAsync(
        int sessionId,
        string blobId,
        float quality,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = quality;
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? rec))
        {
            return ValueTask.FromResult("{\"status\":2}");
        }

        byte[] jpegStub = [0xFF, 0xD8, 0xFF, 0xD9];
        _blobs[blobId] = jpegStub;
        string url = "blob:https://ravia.local/" + blobId;
        string json = string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"status\":0,\"blobId\":\"{blobId}\",\"url\":\"{url}\",\"width\":{rec.Width},\"height\":{rec.Height},\"bytes\":{jpegStub.Length}}}");
        return ValueTask.FromResult(json);
    }

    /// <inheritdoc />
    public ValueTask<int> StartRecordingAsync(
        int sessionId,
        string blobId,
        bool includeAudio,
        int maxDurationMs,
        long maxBytes,
        int bitrate,
        string preferredMimeType,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = maxDurationMs;
        _ = maxBytes;
        _ = bitrate;
        _ = preferredMimeType;
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? rec))
        {
            return ValueTask.FromResult((int)CameraCaptureStatus.NotRunning);
        }

        if (rec.RecordingBlobId is not null)
        {
            return ValueTask.FromResult((int)CameraCaptureStatus.Busy);
        }

        if (NextRecordingStartStatus != CameraCaptureStatus.Succeeded)
        {
            return ValueTask.FromResult((int)NextRecordingStartStatus);
        }

        rec.RecordingBlobId = blobId;
        rec.RecordingIncludeAudio = includeAudio;
        return ValueTask.FromResult((int)CameraCaptureStatus.Succeeded);
    }

    /// <inheritdoc />
    public bool StopRecording(int sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? rec) || rec.RecordingBlobId is null)
        {
            return false;
        }

        CompleteRecording(sessionId, rec, CameraRecordingStopReason.Requested, 2_000);
        return true;
    }

    /// <inheritdoc />
    public void StopSession(int sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out SessionRecord? rec))
        {
            return;
        }

        if (rec.RecordingBlobId is not null)
        {
            CompleteRecording(sessionId, rec, CameraRecordingStopReason.Interrupted, 1_000);
        }

        _ = _sessions.Remove(sessionId);
        _onSessionEvent?.Invoke(sessionId, WebCameraEvents.StateChanged, (int)CameraState.Idle);
        _onAfterEvent?.Invoke();
    }

    /// <inheritdoc />
    public ValueTask<byte[]?> ReadBlobBytesAsync(string blobId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_blobs.TryGetValue(blobId, out byte[]? bytes) ? bytes : null);
    }

    /// <inheritdoc />
    public bool DownloadBlob(string blobId, string fileName)
    {
        _ = fileName;
        if (!_blobs.ContainsKey(blobId))
        {
            return false;
        }

        _downloadedBlobIds.Add(blobId);
        return true;
    }

    /// <inheritdoc />
    public void RevokeBlob(string blobId)
    {
        if (_blobs.Remove(blobId))
        {
            _revokedBlobIds.Add(blobId);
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
        _sessions.Clear();
        _blobs.Clear();
        _onAfterEvent = null;
    }

    private void CompleteRecording(int sessionId, SessionRecord rec, CameraRecordingStopReason reason, int durationMs)
    {
        string blobId = rec.RecordingBlobId!;
        rec.RecordingBlobId = null;
        rec.RecordingIncludeAudio = false;

        byte[] webmStub = [0x1A, 0x45, 0xDF, 0xA3];
        _blobs[blobId] = webmStub;
        string url = "blob:https://ravia.local/" + blobId;
        int status = reason == CameraRecordingStopReason.Error
            ? (int)CameraCaptureStatus.Failed
            : (int)CameraCaptureStatus.Succeeded;
        string payload = string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"status\":{status},\"blobId\":\"{blobId}\",\"url\":\"{url}\",\"durationMs\":{durationMs},\"stopReason\":{(int)reason},\"bytes\":{webmStub.Length}}}");
        _onRecordingStopped?.Invoke(sessionId, (int)reason, payload);
        _onAfterEvent?.Invoke();
    }

    private CameraDeviceInfo SelectDevice(CameraFacing facing, string? deviceId)
    {
        if (!string.IsNullOrEmpty(deviceId))
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                if (string.Equals(_devices[i].DeviceId, deviceId, StringComparison.Ordinal))
                {
                    return _devices[i];
                }
            }
        }

        for (int i = 0; i < _devices.Count; i++)
        {
            if (_devices[i].Facing == facing)
            {
                return _devices[i];
            }
        }

        return _devices.Count > 0
            ? _devices[0]
            : new CameraDeviceInfo("web-default", "Camera", facing, HasTorch: false);
    }

    private sealed class SessionRecord
    {
        public string DeviceId = string.Empty;
        public bool HasTorch;
        public bool TorchEnabled;
        public int Width = 1280;
        public int Height = 720;
        public uint? AttachedCompId;
        public uint AttachedSurfaceKey;
        public string? RecordingBlobId;
        public bool RecordingIncludeAudio;
    }
}
