namespace Ravia.Camera.Web;

/// <summary>Configuration options for <c>Ravia.Camera.Web</c>.</summary>
public sealed class WebCameraOptions
{
    /// <summary>Maximum captured photo/video blobs retained in <see cref="IWebCameraBlobStore"/> before FIFO eviction (default <c>16</c>).</summary>
    public int MaxRetainedBlobs { get; set; } = 16;

    /// <summary>Barcode detection polling interval in milliseconds when <c>BarcodeDetector</c> is active (default <c>200</c>).</summary>
    public int BarcodeScanIntervalMs { get; set; } = 200;

    /// <summary>Preferred <c>MediaRecorder</c> MIME type (default <c>video/webm;codecs=vp9,opus</c>).</summary>
    public string PreferredVideoMimeType { get; set; } = "video/webm;codecs=vp9,opus";
}

/// <summary>
/// Bounded FIFO store for captured browser photos and video recordings identified by virtual
/// <c>ravia-camera-blob://&lt;id&gt;.{jpg,webm}</c> URIs, automatically revoking evicted <c>URL.createObjectURL</c> handles.
/// </summary>
public interface IWebCameraBlobStore : IDisposable
{
    /// <summary>Number of blobs currently retained.</summary>
    int RetainedCount { get; }

    /// <summary>Maximum blobs retained before FIFO eviction.</summary>
    int MaxRetainedBlobs { get; }

    /// <summary>Gets the browser <c>blob:</c> object URL for a virtual <paramref name="virtualUri"/>.</summary>
    bool TryGetObjectUrl(string virtualUri, out string? objectUrl);

    /// <summary>Reads the raw encoded bytes of a retained captured photo or recording.</summary>
    ValueTask<byte[]?> ReadBytesAsync(string virtualUri, CancellationToken ct = default);

    /// <summary>Triggers a browser file download for a retained captured photo or recording.</summary>
    bool Download(string virtualUri, string? fileName = null);

    /// <summary>Revokes a single retained blob and releases its browser <c>blob:</c> URL.</summary>
    void Revoke(string virtualUri);

    /// <summary>Revokes all retained blobs.</summary>
    void RevokeAll();
}

/// <summary>Session event discriminants emitted by <see cref="IWebCameraInterop"/>.</summary>
public static class WebCameraEvents
{
    /// <summary>Session state changed (<c>detail</c> = <see cref="CameraState"/>).</summary>
    public const int StateChanged = 1;

    /// <summary>Underlying <c>MediaStreamTrack</c> muted (e.g. mobile browser backgrounded).</summary>
    public const int TrackMuted = 2;

    /// <summary>Underlying <c>MediaStreamTrack</c> unmuted (tab resumed).</summary>
    public const int TrackUnmuted = 3;

    /// <summary>Underlying <c>MediaStreamTrack</c> ended unexpectedly.</summary>
    public const int TrackEnded = 4;
}

/// <summary>
/// Pluggable browser interop seam for <c>Ravia.Camera.Web</c>, implemented by
/// <see cref="BrowserWebCameraInterop"/> (<c>[JSImport]</c>) and <see cref="InMemoryWebCameraInterop"/>.
/// </summary>
public interface IWebCameraInterop : IDisposable
{
    /// <summary>True when <c>navigator.mediaDevices.getUserMedia</c> is available.</summary>
    bool IsSupported { get; }

    /// <summary>True when the browser exposes <c>BarcodeDetector</c>.</summary>
    bool IsBarcodeDetectorSupported { get; }

    /// <summary>Registers demand-frame wakeup callback invoked after async JS camera events.</summary>
    void SetAfterEventCallback(Action? onAfterEvent);

    /// <summary>Registers camera callbacks (strictly <c>&lt;= 3</c> arguments each).</summary>
    void RegisterCallbacks(
        Action<int, int, int> onSessionEvent,
        Action<int, int, string> onBarcodeDetected,
        Action<int, int, string> onRecordingStopped);

    /// <summary>Enumerates video input devices in <see cref="CameraDeviceTable"/> tab-separated format.</summary>
    ValueTask<string> EnumerateDevicesAsync(CancellationToken ct = default);

    /// <summary>Opens a <c>getUserMedia</c> stream for <paramref name="sessionId"/>, returning JSON status metadata.</summary>
    ValueTask<string> StartSessionAsync(
        int sessionId,
        CameraFacing facing,
        string? deviceId,
        int width,
        int height,
        uint barcodeMask,
        int barcodeIntervalMs,
        CancellationToken ct = default);

    /// <summary>Binds a live <c>MediaStream</c> via <c>srcObject</c> to the DOM <c>&lt;video&gt;</c> element.</summary>
    void AttachPreview(int sessionId, uint componentId, uint surfaceKey);

    /// <summary>Detaches <c>srcObject</c> from the DOM <c>&lt;video&gt;</c> element without stopping capture.</summary>
    void DetachPreview(int sessionId);

    /// <summary>Attempts to toggle torch constraints on the active video track.</summary>
    bool SetTorch(int sessionId, bool enabled);

    /// <summary>Switches the active video track to <paramref name="deviceId"/>.</summary>
    ValueTask<bool> SwitchDeviceAsync(int sessionId, string deviceId, int width, int height, CancellationToken ct = default);

    /// <summary>Captures a JPEG frame into <paramref name="blobId"/> and returns JSON capture metadata.</summary>
    ValueTask<string> CapturePhotoAsync(int sessionId, string blobId, float quality, CancellationToken ct = default);

    /// <summary>Starts <c>MediaRecorder</c> video recording into <paramref name="blobId"/>, returning a <see cref="CameraCaptureStatus"/> code.</summary>
    ValueTask<int> StartRecordingAsync(
        int sessionId,
        string blobId,
        bool includeAudio,
        int maxDurationMs,
        long maxBytes,
        int bitrate,
        string preferredMimeType,
        CancellationToken ct = default);

    /// <summary>Requests stopping the active recording for <paramref name="sessionId"/>.</summary>
    bool StopRecording(int sessionId);

    /// <summary>Stops all media tracks and barcode scanning for <paramref name="sessionId"/>.</summary>
    void StopSession(int sessionId);

    /// <summary>Reads a retained blob as raw bytes.</summary>
    ValueTask<byte[]?> ReadBlobBytesAsync(string blobId, CancellationToken ct = default);

    /// <summary>Triggers browser download for a retained blob.</summary>
    bool DownloadBlob(string blobId, string fileName);

    /// <summary>Revokes a retained browser <c>blob:</c> object URL.</summary>
    void RevokeBlob(string blobId);
}
