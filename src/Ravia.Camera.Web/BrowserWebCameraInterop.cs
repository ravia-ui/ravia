using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Ravia.Camera.Web;

/// <summary>Standalone trim-safe loader for <c>_content/Ravia.Camera.Web/ravia-web-camera.js</c> on Browser WASM.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public static partial class WebCameraModule
{
    /// <summary>Logical <c>[JSImport]</c> module name.</summary>
    public const string ModuleName = "ravia-web-camera";

    /// <summary>Default relative URL of the static web asset ESM module.</summary>
    public const string DefaultModuleUrl = "../_content/Ravia.Camera.Web/ravia-web-camera.js";

    /// <summary>Ensures <c>ravia-web-camera.js</c> is imported and bound for <c>[JSImport]</c> calls.</summary>
    public static Task EnsureLoadedAsync(string moduleUrl = DefaultModuleUrl) =>
        JSHost.ImportAsync(ModuleName, moduleUrl);
}

/// <summary>Browser WASM <c>[JSImport]</c> implementation of <see cref="IWebCameraInterop"/>.</summary>
[SupportedOSPlatform("browser")]
[ExcludeFromCodeCoverage]
public sealed partial class BrowserWebCameraInterop : IWebCameraInterop
{
    private static readonly List<Action<int, int, int>> s_sessionEventListeners = new(2);
    private static readonly List<Action<int, int, string>> s_barcodeListeners = new(2);
    private static readonly List<Action<int, int, string>> s_recordingStoppedListeners = new(2);
    private static readonly List<Action> s_afterEventListeners = new(2);
    private static bool s_callbacksWired;

    private Action? _onAfterEvent;
    private Action<int, int, int>? _onSessionEvent;
    private Action<int, int, string>? _onBarcodeDetected;
    private Action<int, int, string>? _onRecordingStopped;
    private bool _disposed;

    /// <inheritdoc />
    public bool IsSupported => IsSupportedJs();

    /// <inheritdoc />
    public bool IsBarcodeDetectorSupported => IsBarcodeDetectorSupportedJs();

    /// <inheritdoc />
    public void SetAfterEventCallback(Action? onAfterEvent)
    {
        if (_onAfterEvent is not null) _ = s_afterEventListeners.Remove(_onAfterEvent);
        _onAfterEvent = onAfterEvent;
        if (onAfterEvent is not null && !s_afterEventListeners.Contains(onAfterEvent))
        {
            s_afterEventListeners.Add(onAfterEvent);
        }
    }

    /// <inheritdoc />
    public void RegisterCallbacks(
        Action<int, int, int> onSessionEvent,
        Action<int, int, string> onBarcodeDetected,
        Action<int, int, string> onRecordingStopped)
    {
        if (_onSessionEvent is not null) _ = s_sessionEventListeners.Remove(_onSessionEvent);
        if (_onBarcodeDetected is not null) _ = s_barcodeListeners.Remove(_onBarcodeDetected);
        if (_onRecordingStopped is not null) _ = s_recordingStoppedListeners.Remove(_onRecordingStopped);

        _onSessionEvent = onSessionEvent;
        _onBarcodeDetected = onBarcodeDetected;
        _onRecordingStopped = onRecordingStopped;
        s_sessionEventListeners.Add(onSessionEvent);
        s_barcodeListeners.Add(onBarcodeDetected);
        s_recordingStoppedListeners.Add(onRecordingStopped);

        if (!s_callbacksWired)
        {
            s_callbacksWired = true;
            RegisterCallbacksJs(DispatchSessionEvent, DispatchBarcodeDetected, DispatchRecordingStopped);
        }
    }

    /// <inheritdoc />
    public async ValueTask<string> EnumerateDevicesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await EnumerateDevicesJs().ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async ValueTask<string> StartSessionAsync(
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
        return await StartSessionJs(
            sessionId,
            (int)facing,
            deviceId ?? string.Empty,
            width,
            height,
            unchecked((int)barcodeMask),
            barcodeIntervalMs).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public void AttachPreview(int sessionId, uint componentId, uint surfaceKey) =>
        AttachPreviewJs(sessionId, unchecked((int)componentId), unchecked((int)surfaceKey));

    /// <inheritdoc />
    public void DetachPreview(int sessionId) => DetachPreviewJs(sessionId);

    /// <inheritdoc />
    public bool SetTorch(int sessionId, bool enabled) => SetTorchJs(sessionId, enabled);

    /// <inheritdoc />
    public async ValueTask<bool> SwitchDeviceAsync(
        int sessionId,
        string deviceId,
        int width,
        int height,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await SwitchDeviceJs(sessionId, deviceId, width, height).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async ValueTask<string> CapturePhotoAsync(
        int sessionId,
        string blobId,
        float quality,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await CapturePhotoJs(sessionId, blobId, quality).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public async ValueTask<int> StartRecordingAsync(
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
        return await StartRecordingJs(
            sessionId,
            blobId,
            includeAudio,
            maxDurationMs,
            maxBytes,
            bitrate,
            preferredMimeType ?? string.Empty).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public bool StopRecording(int sessionId) => StopRecordingJs(sessionId);

    /// <inheritdoc />
    public void StopSession(int sessionId) => StopSessionJs(sessionId);

    /// <inheritdoc />
    public async ValueTask<byte[]?> ReadBlobBytesAsync(string blobId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string b64 = await ReadBlobBase64Js(blobId).ConfigureAwait(true);
        return string.IsNullOrEmpty(b64) ? null : Convert.FromBase64String(b64);
    }

    /// <inheritdoc />
    public bool DownloadBlob(string blobId, string fileName) => DownloadBlobJs(blobId, fileName);

    /// <inheritdoc />
    public void RevokeBlob(string blobId) => RevokeBlobJs(blobId);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_onSessionEvent is not null) _ = s_sessionEventListeners.Remove(_onSessionEvent);
        if (_onBarcodeDetected is not null) _ = s_barcodeListeners.Remove(_onBarcodeDetected);
        if (_onRecordingStopped is not null) _ = s_recordingStoppedListeners.Remove(_onRecordingStopped);
        if (_onAfterEvent is not null) _ = s_afterEventListeners.Remove(_onAfterEvent);
        _onAfterEvent = null;
        _onSessionEvent = null;
        _onBarcodeDetected = null;
        _onRecordingStopped = null;

        if (s_sessionEventListeners.Count == 0 &&
            s_barcodeListeners.Count == 0 &&
            s_recordingStoppedListeners.Count == 0 &&
            s_afterEventListeners.Count == 0)
        {
            DisposeAllJs();
        }
    }

    private static void DispatchSessionEvent(int sessionId, int eventKind, int detailCode)
    {
        for (int i = 0; i < s_sessionEventListeners.Count; i++) s_sessionEventListeners[i](sessionId, eventKind, detailCode);
        for (int i = 0; i < s_afterEventListeners.Count; i++) s_afterEventListeners[i]();
    }

    private static void DispatchBarcodeDetected(int sessionId, int formatMask, string rawValue)
    {
        for (int i = 0; i < s_barcodeListeners.Count; i++) s_barcodeListeners[i](sessionId, formatMask, rawValue);
        for (int i = 0; i < s_afterEventListeners.Count; i++) s_afterEventListeners[i]();
    }

    private static void DispatchRecordingStopped(int sessionId, int stopReasonCode, string payloadJson)
    {
        for (int i = 0; i < s_recordingStoppedListeners.Count; i++) s_recordingStoppedListeners[i](sessionId, stopReasonCode, payloadJson);
        for (int i = 0; i < s_afterEventListeners.Count; i++) s_afterEventListeners[i]();
    }

    [JSImport("isSupported", WebCameraModule.ModuleName)]
    private static partial bool IsSupportedJs();

    [JSImport("isBarcodeDetectorSupported", WebCameraModule.ModuleName)]
    private static partial bool IsBarcodeDetectorSupportedJs();

    [JSImport("registerCallbacks", WebCameraModule.ModuleName)]
    private static partial void RegisterCallbacksJs(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.Number>>] Action<int, int, int> onSessionEvent,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.String>>] Action<int, int, string> onBarcodeDetected,
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.Number, JSType.String>>] Action<int, int, string> onRecordingStopped);

    [JSImport("enumerateDevicesAsync", WebCameraModule.ModuleName)]
    private static partial Task<string> EnumerateDevicesJs();

    [JSImport("startSessionAsync", WebCameraModule.ModuleName)]
    private static partial Task<string> StartSessionJs(
        int sessionId,
        int facing,
        string deviceId,
        int width,
        int height,
        int barcodeMask,
        int barcodeIntervalMs);

    [JSImport("attachPreview", WebCameraModule.ModuleName)]
    private static partial void AttachPreviewJs(int sessionId, int compId, int surfaceKey);

    [JSImport("detachPreview", WebCameraModule.ModuleName)]
    private static partial void DetachPreviewJs(int sessionId);

    [JSImport("setTorch", WebCameraModule.ModuleName)]
    private static partial bool SetTorchJs(int sessionId, bool enabled);

    [JSImport("switchDeviceAsync", WebCameraModule.ModuleName)]
    private static partial Task<bool> SwitchDeviceJs(int sessionId, string deviceId, int width, int height);

    [JSImport("capturePhotoAsync", WebCameraModule.ModuleName)]
    private static partial Task<string> CapturePhotoJs(int sessionId, string blobId, double quality);

    [JSImport("startRecordingAsync", WebCameraModule.ModuleName)]
    private static partial Task<int> StartRecordingJs(
        int sessionId,
        string blobId,
        bool includeAudio,
        int maxDurationMs,
        [JSMarshalAs<JSType.Number>] long maxBytes,
        int bitrate,
        string preferredMimeType);

    [JSImport("stopRecording", WebCameraModule.ModuleName)]
    private static partial bool StopRecordingJs(int sessionId);

    [JSImport("stopSession", WebCameraModule.ModuleName)]
    private static partial void StopSessionJs(int sessionId);

    [JSImport("readBlobBase64Async", WebCameraModule.ModuleName)]
    private static partial Task<string> ReadBlobBase64Js(string blobId);

    [JSImport("downloadBlob", WebCameraModule.ModuleName)]
    private static partial bool DownloadBlobJs(string blobId, string fileName);

    [JSImport("revokeBlob", WebCameraModule.ModuleName)]
    private static partial void RevokeBlobJs(string blobId);

    [JSImport("disposeAll", WebCameraModule.ModuleName)]
    private static partial void DisposeAllJs();
}
