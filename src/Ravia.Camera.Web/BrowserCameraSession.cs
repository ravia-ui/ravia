using System.Text.Json;
using Ravia.Bridge;

namespace Ravia.Camera.Web;

/// <summary>
/// Browser <see cref="ICameraSession"/> over <c>navigator.mediaDevices.getUserMedia</c>, canvas JPEG still capture,
/// <c>MediaRecorder</c> video recording, and optional <c>BarcodeDetector</c>. Reports
/// <see cref="UsesVirtualCapturePaths"/> as <c>true</c> so <see cref="CameraView"/> preserves virtual
/// <c>ravia-camera-blob://</c> capture URIs without creating OS filesystem cache directories, and coordinates
/// audio recording tracks with <see cref="MicrophoneArbiter.Shared"/>.
/// </summary>
public sealed class BrowserCameraSession : ICameraSession
{
    private readonly BrowserCameraService _service;
    private readonly IWebCameraInterop _interop;
    private readonly int _sessionId;
    private readonly CameraOptions _options;

    private CameraState _state = CameraState.Idle;
    private string? _activeDeviceId;
    private bool _hasTorch;
    private bool _isRecording;
    private bool _startingRecording;
    private bool _ownsMicArbiter;
    private TaskCompletionSource<CameraRecordingResult>? _pendingStopTcs;
    private uint? _boundCompId;
    private uint _boundSurfaceKey;
    private bool _previewAttached;
    private bool _disposed;

    internal BrowserCameraSession(
        BrowserCameraService service,
        IWebCameraInterop interop,
        int sessionId,
        CameraOptions options)
    {
        _service = service;
        _interop = interop;
        _sessionId = sessionId;
        _options = options;
    }

    /// <summary>Assigned browser camera session identifier.</summary>
    public int SessionId => _sessionId;

    /// <inheritdoc />
    public CameraState State => _state;

    /// <inheritdoc />
    public CameraPreviewMode ActivePreviewMode => CameraPreviewMode.GpuViewport;

    /// <inheritdoc />
    public CameraFrameOrientation FrameOrientation => CameraFrameOrientation.Upright;

    /// <inheritdoc />
    public IGpuViewport? PreviewViewport => null;

    /// <inheritdoc />
    public INativeHostSurface? UnderlaySurface => null;

    /// <inheritdoc />
    public bool UsesVirtualCapturePaths => true;

    /// <inheritdoc />
    public CameraCapabilities Capabilities
    {
        get
        {
            if (!_interop.IsSupported)
            {
                return CameraCapabilities.None;
            }

            CameraCapabilities caps = CameraCapabilities.LensSwitching;
            if ((_options.CaptureModes & CameraCaptureModes.Photo) != 0)
            {
                caps |= CameraCapabilities.Photo;
            }

            if ((_options.CaptureModes & CameraCaptureModes.Video) != 0)
            {
                caps |= CameraCapabilities.Video | CameraCapabilities.VideoWithAudio;
            }

            if (_hasTorch)
            {
                caps |= CameraCapabilities.Flash;
            }

            if (_interop.IsBarcodeDetectorSupported)
            {
                caps |= CameraCapabilities.BarcodeWithCapture;
            }

            return caps;
        }
    }

    /// <inheritdoc />
    public string? ActiveDeviceId => _activeDeviceId;

    /// <inheritdoc />
    public bool IsRecording => _isRecording;

    /// <inheritdoc />
    public event Action<CameraState>? StateChanged;

    /// <inheritdoc />
    public event Action<BarcodeDetection>? BarcodeDetected;

    /// <inheritdoc />
    public event Action<CameraRecordingResult>? RecordingCompleted;

    /// <inheritdoc />
    public async ValueTask StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_interop.IsSupported)
        {
            SetState(CameraState.Unavailable);
            return;
        }

        if (_state is CameraState.Running or CameraState.Starting)
        {
            return;
        }

        _previewAttached = false;
        SetState(CameraState.Starting);
        string json;
        try
        {
            json = await _interop.StartSessionAsync(
                _sessionId,
                _options.Facing,
                _options.DeviceId,
                (int)_options.TargetWidth,
                (int)_options.TargetHeight,
                (uint)_options.BarcodeFormats,
                _service.Options.BarcodeScanIntervalMs,
                cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && _state == CameraState.Starting)
            {
                SetState(CameraState.Idle);
            }

            throw;
        }
        catch
        {
            if (!_disposed && _state == CameraState.Starting)
            {
                SetState(CameraState.Faulted);
            }

            throw;
        }

        if (_disposed || _state != CameraState.Starting)
        {
            _interop.StopSession(_sessionId);
            return;
        }

        CameraState next = CameraState.Faulted;
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                if (root.TryGetProperty("status", out JsonElement stEl) && stEl.TryGetInt32(out int code) &&
                    code >= (int)CameraState.Idle && code <= (int)CameraState.Faulted)
                {
                    next = (CameraState)code;
                }

                if (root.TryGetProperty("deviceId", out JsonElement devEl) && devEl.ValueKind == JsonValueKind.String)
                {
                    string? dev = devEl.GetString();
                    _activeDeviceId = string.IsNullOrEmpty(dev) ? _options.DeviceId : dev;
                }

                if (root.TryGetProperty("hasTorch", out JsonElement torchEl) && torchEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    _hasTorch = torchEl.GetBoolean();
                }
            }
            catch
            {
                next = CameraState.Faulted;
            }
        }

        SetState(next);
        if (!_disposed && _state == CameraState.Running)
        {
            if (_boundCompId.HasValue && !_previewAttached)
            {
                _previewAttached = true;
                _interop.AttachPreview(_sessionId, _boundCompId.Value, _boundSurfaceKey);
            }

            if (_options.EnableTorch)
            {
                _ = TrySetTorch(true);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _interop.StopSession(_sessionId);
        _previewAttached = false;
        _isRecording = false;
        ReleaseMicArbiter();
        SetState(CameraState.Idle);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public bool TrySetTorch(bool enabled)
    {
        if (_disposed || _state != CameraState.Running)
        {
            return false;
        }

        return _interop.SetTorch(_sessionId, enabled);
    }

    /// <inheritdoc />
    public async ValueTask<bool> SwitchDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        if (_disposed || _state != CameraState.Running || _isRecording || string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        bool ok = await _interop.SwitchDeviceAsync(
            _sessionId,
            deviceId,
            (int)_options.TargetWidth,
            (int)_options.TargetHeight,
            cancellationToken).ConfigureAwait(true);

        if (ok && !_disposed)
        {
            _activeDeviceId = deviceId;
        }

        return ok;
    }

    /// <inheritdoc />
    public async ValueTask<CameraPhotoResult> CapturePhotoAsync(
        CameraPhotoOptions options = default,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || _state != CameraState.Running)
        {
            return new CameraPhotoResult(CameraCaptureStatus.NotRunning, null, 0, 0, FrameOrientation);
        }

        if ((Capabilities & CameraCapabilities.Photo) == 0)
        {
            return new CameraPhotoResult(CameraCaptureStatus.Unsupported, null, 0, 0, FrameOrientation);
        }

        string blobId = _service.InternalBlobStore.AllocateBlobId(".jpg");
        float quality = options.Quality > 0f && options.Quality <= 1f ? options.Quality : 0.9f;
        string json = await _interop.CapturePhotoAsync(_sessionId, blobId, quality, cancellationToken).ConfigureAwait(true);

        if (string.IsNullOrEmpty(json))
        {
            return new CameraPhotoResult(CameraCaptureStatus.Failed, null, 0, 0, FrameOrientation, "Empty capture response.");
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            int statusCode = root.TryGetProperty("status", out JsonElement stEl) && stEl.TryGetInt32(out int s) ? s : (int)CameraCaptureStatus.Failed;
            var status = statusCode >= 0 && statusCode <= (int)CameraCaptureStatus.Cancelled
                ? (CameraCaptureStatus)statusCode
                : CameraCaptureStatus.Failed;
            if (status != CameraCaptureStatus.Succeeded)
            {
                string? err = root.TryGetProperty("error", out JsonElement errEl) ? errEl.GetString() : null;
                return new CameraPhotoResult(status, null, 0, 0, FrameOrientation, err);
            }

            string objectUrl = root.TryGetProperty("url", out JsonElement urlEl) ? (urlEl.GetString() ?? string.Empty) : string.Empty;
            int width = root.TryGetProperty("width", out JsonElement wEl) && wEl.TryGetInt32(out int w) ? w : (int)_options.TargetWidth;
            int height = root.TryGetProperty("height", out JsonElement hEl) && hEl.TryGetInt32(out int h) ? h : (int)_options.TargetHeight;
            string virtualUri = _service.InternalBlobStore.Register(blobId, objectUrl);
            return new CameraPhotoResult(CameraCaptureStatus.Succeeded, virtualUri, width, height, FrameOrientation);
        }
        catch (Exception ex)
        {
            return new CameraPhotoResult(CameraCaptureStatus.Failed, null, 0, 0, FrameOrientation, ex.Message);
        }
    }

    /// <inheritdoc />
    public async ValueTask<CameraCaptureStatus> StartRecordingAsync(
        CameraRecordingOptions options,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || _state != CameraState.Running)
        {
            return CameraCaptureStatus.NotRunning;
        }

        if ((Capabilities & CameraCapabilities.Video) == 0)
        {
            return CameraCaptureStatus.Unsupported;
        }

        if (_isRecording || _startingRecording)
        {
            return CameraCaptureStatus.Busy;
        }

        _startingRecording = true;
        bool acquiredMic = false;
        try
        {
            if (options.IncludeAudio)
            {
                if (!MicrophoneArbiter.Shared.TryAcquire(MicrophoneClient.CameraRecording))
                {
                    return CameraCaptureStatus.MicrophoneBusy;
                }

                acquiredMic = true;
                _ownsMicArbiter = true;
            }

            string blobId = _service.InternalBlobStore.AllocateBlobId(".webm");
            int maxDurationMs = options.MaxDuration > TimeSpan.Zero ? (int)Math.Min(int.MaxValue, options.MaxDuration.TotalMilliseconds) : 0;
            long maxBytes = options.MaxFileSizeBytes > 0 ? options.MaxFileSizeBytes : 0L;
            int bitrate = options.Quality switch
            {
                CameraVideoQuality.Low => 2_000_000,
                CameraVideoQuality.Medium => 6_000_000,
                _ => 12_000_000,
            };

            int statusCode = await _interop.StartRecordingAsync(
                _sessionId,
                blobId,
                options.IncludeAudio,
                maxDurationMs,
                maxBytes,
                bitrate,
                _service.Options.PreferredVideoMimeType,
                cancellationToken).ConfigureAwait(true);

            if (_disposed || _state != CameraState.Running)
            {
                _ = _interop.StopRecording(_sessionId);
                if (acquiredMic)
                {
                    ReleaseMicArbiter();
                }

                return CameraCaptureStatus.Cancelled;
            }

            CameraCaptureStatus status = statusCode >= 0 && statusCode <= (int)CameraCaptureStatus.Cancelled
                ? (CameraCaptureStatus)statusCode
                : CameraCaptureStatus.Failed;

            if (status != CameraCaptureStatus.Succeeded)
            {
                if (acquiredMic)
                {
                    ReleaseMicArbiter();
                }

                return status;
            }

            _isRecording = true;
            return CameraCaptureStatus.Succeeded;
        }
        catch
        {
            if (acquiredMic)
            {
                ReleaseMicArbiter();
            }

            throw;
        }
        finally
        {
            _startingRecording = false;
        }
    }

    /// <inheritdoc />
    public ValueTask<CameraRecordingResult> StopRecordingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed || !_isRecording)
        {
            return new(new CameraRecordingResult(CameraCaptureStatus.NotRunning, null, default, CameraRecordingStopReason.None));
        }

        var tcs = new TaskCompletionSource<CameraRecordingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingStopTcs = tcs;
        bool issued = _interop.StopRecording(_sessionId);
        if (!issued)
        {
            _pendingStopTcs = null;
            _isRecording = false;
            ReleaseMicArbiter();
            return new(new CameraRecordingResult(CameraCaptureStatus.NotRunning, null, default, CameraRecordingStopReason.None));
        }

        return tcs.Task.IsCompleted
            ? new ValueTask<CameraRecordingResult>(tcs.Task.Result)
            : new ValueTask<CameraRecordingResult>(tcs.Task);
    }

    internal void BindPreviewDom(uint componentId, uint surfaceKey)
    {
        if (_disposed)
        {
            return;
        }

        bool sameTarget = _boundCompId == componentId && _boundSurfaceKey == surfaceKey;
        if (sameTarget && (_previewAttached || _state != CameraState.Running))
        {
            return;
        }

        _boundCompId = componentId;
        _boundSurfaceKey = surfaceKey;
        if (_state == CameraState.Running)
        {
            _previewAttached = true;
            _interop.AttachPreview(_sessionId, componentId, surfaceKey);
        }
        else
        {
            _previewAttached = false;
        }
    }

    internal void UnbindPreviewDom()
    {
        if (!_boundCompId.HasValue)
        {
            return;
        }

        _boundCompId = null;
        _boundSurfaceKey = 0;
        _previewAttached = false;
        _interop.DetachPreview(_sessionId);
    }

    internal void OnInteropSessionEvent(int eventKind, int detailCode)
    {
        if (_disposed)
        {
            return;
        }

        CameraState next = eventKind switch
        {
            WebCameraEvents.TrackMuted => CameraState.Paused,
            WebCameraEvents.TrackUnmuted => CameraState.Running,
            WebCameraEvents.TrackEnded => CameraState.Faulted,
            _ => detailCode >= (int)CameraState.Idle && detailCode <= (int)CameraState.Faulted
                ? (CameraState)detailCode
                : _state,
        };

        if (eventKind is WebCameraEvents.TrackMuted or WebCameraEvents.TrackEnded)
        {
            ReleaseMicArbiter();
        }

        SetState(next);
        if (!_disposed && _state == CameraState.Running && _boundCompId.HasValue && !_previewAttached)
        {
            _previewAttached = true;
            _interop.AttachPreview(_sessionId, _boundCompId.Value, _boundSurfaceKey);
        }
    }

    internal void OnInteropBarcodeDetected(uint formatMask, string rawValue)
    {
        if (_disposed || string.IsNullOrEmpty(rawValue))
        {
            return;
        }

        var detection = new BarcodeDetection(rawValue, (BarcodeFormat)formatMask, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        BarcodeDetected?.Invoke(detection);
    }

    internal void OnInteropRecordingStopped(int stopReasonCode, string payloadJson)
    {
        _isRecording = false;
        ReleaseMicArbiter();

        if (_disposed)
        {
            RevokeOrphanedRecordingBlob(payloadJson);
            return;
        }

        CameraRecordingResult result = ParseRecordingResult(stopReasonCode, payloadJson);
        TaskCompletionSource<CameraRecordingResult>? tcs = Interlocked.Exchange(ref _pendingStopTcs, null);
        _ = tcs?.TrySetResult(result);
        RecordingCompleted?.Invoke(result);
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
            // Best-effort cleanup for late callback after disposal.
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
        UnbindPreviewDom();
        _interop.StopSession(_sessionId);
        _previewAttached = false;
        _isRecording = false;
        ReleaseMicArbiter();
        _ = Interlocked.Exchange(ref _pendingStopTcs, null)?.TrySetResult(
            new CameraRecordingResult(CameraCaptureStatus.Cancelled, null, default, CameraRecordingStopReason.Interrupted));
        _service.UnregisterSession(_sessionId);
    }

    private CameraRecordingResult ParseRecordingResult(int fallbackReasonCode, string? json)
    {
        CameraRecordingStopReason reason = fallbackReasonCode >= 0 && fallbackReasonCode <= (int)CameraRecordingStopReason.Error
            ? (CameraRecordingStopReason)fallbackReasonCode
            : CameraRecordingStopReason.Requested;

        if (string.IsNullOrEmpty(json))
        {
            return new CameraRecordingResult(CameraCaptureStatus.Failed, null, TimeSpan.Zero, reason, ErrorMessage: "Empty recording payload.");
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            int stCode = root.TryGetProperty("status", out JsonElement stEl) && stEl.TryGetInt32(out int s) ? s : (int)CameraCaptureStatus.Failed;
            CameraCaptureStatus status = stCode >= 0 && stCode <= (int)CameraCaptureStatus.Cancelled
                ? (CameraCaptureStatus)stCode
                : CameraCaptureStatus.Failed;
            int durMs = root.TryGetProperty("durationMs", out JsonElement dEl) && dEl.TryGetInt32(out int d) ? Math.Max(0, d) : 0;
            if (root.TryGetProperty("stopReason", out JsonElement rEl) && rEl.TryGetInt32(out int rc) &&
                rc >= 0 && rc <= (int)CameraRecordingStopReason.Error)
            {
                reason = (CameraRecordingStopReason)rc;
            }

            if (status != CameraCaptureStatus.Succeeded)
            {
                return new CameraRecordingResult(status, null, TimeSpan.FromMilliseconds(durMs), reason);
            }

            string blobId = root.TryGetProperty("blobId", out JsonElement bEl) ? (bEl.GetString() ?? string.Empty) : string.Empty;
            string objectUrl = root.TryGetProperty("url", out JsonElement uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
            string virtualUri = !string.IsNullOrEmpty(blobId)
                ? _service.InternalBlobStore.Register(blobId, objectUrl)
                : string.Empty;

            return new CameraRecordingResult(CameraCaptureStatus.Succeeded, virtualUri, TimeSpan.FromMilliseconds(durMs), reason);
        }
        catch (Exception ex)
        {
            return new CameraRecordingResult(CameraCaptureStatus.Failed, null, TimeSpan.Zero, CameraRecordingStopReason.Error, ErrorMessage: ex.Message);
        }
    }

    private void ReleaseMicArbiter()
    {
        if (_ownsMicArbiter)
        {
            _ownsMicArbiter = false;
            _ = MicrophoneArbiter.Shared.Release(MicrophoneClient.CameraRecording);
        }
    }

    private void SetState(CameraState next)
    {
        if (next is not (CameraState.Running or CameraState.Paused))
        {
            _previewAttached = false;
        }

        if (_state == next)
        {
            return;
        }

        _state = next;
        StateChanged?.Invoke(next);
    }
}
