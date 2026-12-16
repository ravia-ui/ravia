namespace Ravia.Camera;

/// <summary>Physical lens orientation requested for a camera capture session.</summary>
public enum CameraFacing : byte
{
    /// <summary>Rear/world-facing primary camera.</summary>
    Back = 0,

    /// <summary>Front/user-facing selfie or FaceTime camera.</summary>
    Front = 1,

    /// <summary>External USB / Continuity camera.</summary>
    External = 2,
}

/// <summary>Rendering transport used by <see cref="CameraView"/> to display live camera frames.</summary>
public enum CameraPreviewMode : byte
{
    /// <summary>
    /// Default zero-copy GPU external texture composited inside Ravia's main pass via
    /// <c>&lt;GpuViewport&gt;</c> (Apple <c>IOSurfaceRef</c> / Android Vulkan <c>AHardwareBuffer</c>),
    /// supporting rounded clips and overlays without transparent swapchain mode.
    /// </summary>
    GpuViewport = 0,

    /// <summary>
    /// Optional OS underlay surface hosted behind Ravia's swapchain via <c>&lt;NativeHost&gt;</c>
    /// (<c>AVCaptureVideoPreviewLayer</c> on Apple, <c>SurfaceView</c> on Android when
    /// <c>UseNativeHostUnderlay()</c> is opted in; gracefully falls back to <see cref="GpuViewport"/>
    /// when underlay mode is unavailable).
    /// </summary>
    NativeUnderlay = 1,
}

/// <summary>Clockwise frame orientation reported by the underlying camera sensor.</summary>
public enum CameraFrameOrientation : ushort
{
    /// <summary>Upright (0°).</summary>
    Upright = 0,

    /// <summary>Rotated 90° clockwise.</summary>
    Rotate90 = 90,

    /// <summary>Rotated 180°.</summary>
    Rotate180 = 180,

    /// <summary>Rotated 270° clockwise.</summary>
    Rotate270 = 270,
}

/// <summary>Barcode / 2D symbologies enabled during camera capture.</summary>
[Flags]
public enum BarcodeFormat : uint
{
    /// <summary>Barcode detection disabled (0 CPU/Vision overhead).</summary>
    None = 0,

    /// <summary>QR Code.</summary>
    QrCode = 1u << 0,

    /// <summary>EAN-13 linear barcode.</summary>
    Ean13 = 1u << 1,

    /// <summary>EAN-8 linear barcode.</summary>
    Ean8 = 1u << 2,

    /// <summary>Code 128 linear barcode.</summary>
    Code128 = 1u << 3,

    /// <summary>Code 39 linear barcode.</summary>
    Code39 = 1u << 4,

    /// <summary>PDF417 2D stacked barcode.</summary>
    Pdf417 = 1u << 5,

    /// <summary>Data Matrix 2D barcode.</summary>
    DataMatrix = 1u << 6,

    /// <summary>Aztec 2D barcode.</summary>
    Aztec = 1u << 7,

    /// <summary>UPC-A linear barcode.</summary>
    UpcA = 1u << 8,

    /// <summary>UPC-E linear barcode.</summary>
    UpcE = 1u << 9,

    /// <summary>All supported 1D and 2D barcode formats.</summary>
    All = 0x3FFu,
}

/// <summary>Lifecycle state of an <see cref="ICameraSession"/>.</summary>
public enum CameraState : byte
{
    /// <summary>Session created and idle (0.0% idle CPU).</summary>
    Idle = 0,

    /// <summary>Requesting OS permissions or opening capture hardware.</summary>
    Starting = 1,

    /// <summary>Actively streaming frames (and optional barcode detections).</summary>
    Running = 2,

    /// <summary>Paused (e.g., app backgrounded or <c>Active="false"</c>; 0.0% idle CPU).</summary>
    Paused = 3,

    /// <summary>OS camera permission was denied by the user.</summary>
    PermissionDenied = 4,

    /// <summary>No compatible camera hardware or platform adapter is available.</summary>
    Unavailable = 5,

    /// <summary>Capture hardware or session encountered an error.</summary>
    Faulted = 6,
}

/// <summary>Configuration options passed when creating an <see cref="ICameraSession"/>.</summary>
/// <remarks>
/// The positional parameter list is frozen for binary compatibility (constructor and <c>Deconstruct</c>);
/// newer options are init-only properties.
/// </remarks>
public readonly record struct CameraOptions(
    CameraFacing Facing = CameraFacing.Back,
    CameraPreviewMode PreviewMode = CameraPreviewMode.GpuViewport,
    BarcodeFormat BarcodeFormats = BarcodeFormat.None,
    uint TargetWidth = 1280,
    uint TargetHeight = 720,
    bool EnableTorch = false)
{
    /// <summary>
    /// Specific logical device from <see cref="ICameraService.GetAvailableDevices"/>; <c>null</c> selects the first
    /// device matching <see cref="Facing"/>.
    /// </summary>
    public string? DeviceId { get; init; }

    /// <summary>Capture outputs to configure in addition to the preview (default <see cref="CameraCaptureModes.Preview"/>).</summary>
    public CameraCaptureModes CaptureModes { get; init; }
}

/// <summary>Decoded barcode payload emitted by an active <see cref="ICameraSession"/>.</summary>
public readonly record struct BarcodeDetection(
    string RawValue,
    BarcodeFormat Format,
    long TimestampUnixMs = 0);

/// <summary>Describes an available logical camera device.</summary>
/// <remarks>The positional parameter list is frozen for binary compatibility; newer metadata is init-only.</remarks>
public readonly record struct CameraDeviceInfo(
    string DeviceId,
    string DisplayName,
    CameraFacing Facing,
    bool HasTorch)
{
    /// <summary>Lens classification (from the OS device type or the 35 mm-equivalent focal length).</summary>
    public CameraLensKind Lens { get; init; }

    /// <summary>35 mm-equivalent focal length in millimetres, or <c>0</c> when unknown.</summary>
    public float Equivalent35mmFocalLength { get; init; }

    /// <summary><c>true</c> for logical multi-camera devices that switch constituent lenses automatically.</summary>
    public bool IsVirtual { get; init; }
}

/// <summary>
/// Active camera capture session supplying either a <see cref="PreviewViewport"/> (<c>&lt;GpuViewport&gt;</c>)
/// or an <see cref="UnderlaySurface"/> (<c>&lt;NativeHost&gt;</c>) and optional QR/barcode detections.
/// </summary>
public interface ICameraSession : IDisposable
{
    /// <summary>Current capture lifecycle state.</summary>
    CameraState State { get; }

    /// <summary>Effective preview transport active for this session.</summary>
    CameraPreviewMode ActivePreviewMode { get; }

    /// <summary>Latest sensor frame orientation.</summary>
    CameraFrameOrientation FrameOrientation { get; }

    /// <summary>Ready-to-bind <see cref="IGpuViewport"/> when running in <see cref="CameraPreviewMode.GpuViewport"/> mode.</summary>
    IGpuViewport? PreviewViewport { get; }

    /// <summary>Optional <see cref="INativeHostSurface"/> when running in <see cref="CameraPreviewMode.NativeUnderlay"/> mode.</summary>
    INativeHostSurface? UnderlaySurface { get; }

    /// <summary>Raised whenever <see cref="State"/> transitions.</summary>
    event Action<CameraState>? StateChanged;

    /// <summary>Raised when a barcode matching <see cref="CameraOptions.BarcodeFormats"/> is decoded.</summary>
    event Action<BarcodeDetection>? BarcodeDetected;

    /// <summary>Starts capture (requesting OS camera permissions if required).</summary>
    ValueTask StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops capture immediately so the host returns to 0.0% idle CPU.</summary>
    ValueTask StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Attempts to enable or disable the device torch/flash.</summary>
    bool TrySetTorch(bool enabled);

    /// <summary>
    /// Capture capabilities of this session for its configured <see cref="CameraOptions.CaptureModes"/>
    /// (default <see cref="CameraCapabilities.None"/> for legacy preview-only implementations).
    /// </summary>
    CameraCapabilities Capabilities => CameraCapabilities.None;

    /// <summary>Logical device currently streaming, or <c>null</c> when unknown.</summary>
    string? ActiveDeviceId => null;

    /// <summary><c>true</c> while a video recording is in progress.</summary>
    bool IsRecording => false;

    /// <summary>
    /// <c>true</c> when the session stores captured photos and recordings in virtual URIs (for example browser
    /// <c>ravia-camera-blob://</c> object URLs) rather than OS filesystem paths, so <see cref="CameraView"/>
    /// leaves <c>OutputPath</c> as <c>null</c> instead of creating a filesystem cache directory.
    /// </summary>
    bool UsesVirtualCapturePaths => false;

    /// <summary>
    /// Captures a still photo to a file (requires <see cref="CameraCapabilities.Photo"/>). Legacy implementations
    /// return <see cref="CameraCaptureStatus.Unsupported"/>.
    /// </summary>
    ValueTask<CameraPhotoResult> CapturePhotoAsync(CameraPhotoOptions options = default, CancellationToken cancellationToken = default) =>
        new(new CameraPhotoResult(CameraCaptureStatus.Unsupported, null, 0, 0, default));

    /// <summary>
    /// Starts recording video to an <c>.mp4</c> file (requires <see cref="CameraCapabilities.Video"/>). Returns
    /// <see cref="CameraCaptureStatus.MicrophoneBusy"/> when <see cref="CameraRecordingOptions.IncludeAudio"/> is set
    /// and another client owns the microphone.
    /// </summary>
    ValueTask<CameraCaptureStatus> StartRecordingAsync(CameraRecordingOptions options, CancellationToken cancellationToken = default) =>
        new(CameraCaptureStatus.Unsupported);

    /// <summary>Stops the active recording and returns the finished file (also raised through <see cref="RecordingCompleted"/>).</summary>
    ValueTask<CameraRecordingResult> StopRecordingAsync(CancellationToken cancellationToken = default) =>
        new(new CameraRecordingResult(CameraCaptureStatus.Unsupported, null, default, default));

    /// <summary>
    /// Switches to another logical device without recreating the session (requires
    /// <see cref="CameraCapabilities.LensSwitching"/>). Returns <c>false</c> when unsupported, unknown or recording.
    /// </summary>
    ValueTask<bool> SwitchDeviceAsync(string deviceId, CancellationToken cancellationToken = default) => new(false);

    /// <summary>
    /// Raised (possibly off the UI thread) when a recording finishes for any reason. The default implementation is
    /// a no-op that drops handlers, so check <see cref="Capabilities"/> for <see cref="CameraCapabilities.Video"/>
    /// before subscribing.
    /// </summary>
    event Action<CameraRecordingResult>? RecordingCompleted
    {
        add { }
        remove { }
    }
}

/// <summary>
/// Platform-neutral camera service registered on <c>RaviaBridgeServices</c> via
/// <see cref="RaviaCameraPluginExtensions.UseCamera"/> and layered by federated
/// <c>Ravia.Camera.Apple</c> / <c>Ravia.Camera.Android</c> adapters.
/// </summary>
public interface ICameraService
{
    /// <summary>True when backed by a live platform camera adapter or deterministic test fake.</summary>
    bool IsSupported { get; }

    /// <summary>Enumerates known camera devices without allocating per frame.</summary>
    IReadOnlyList<CameraDeviceInfo> GetAvailableDevices();

    /// <summary>Creates a new camera capture session configured with <paramref name="options"/>.</summary>
    ICameraSession CreateSession(CameraOptions options, IExternalTextureHost? externalTextures = null);
}
