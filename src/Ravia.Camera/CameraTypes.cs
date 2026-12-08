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
public readonly record struct CameraOptions(
    CameraFacing Facing = CameraFacing.Back,
    CameraPreviewMode PreviewMode = CameraPreviewMode.GpuViewport,
    BarcodeFormat BarcodeFormats = BarcodeFormat.None,
    uint TargetWidth = 1280,
    uint TargetHeight = 720,
    bool EnableTorch = false);

/// <summary>Decoded barcode payload emitted by an active <see cref="ICameraSession"/>.</summary>
public readonly record struct BarcodeDetection(
    string RawValue,
    BarcodeFormat Format,
    long TimestampUnixMs = 0);

/// <summary>Describes an available physical or virtual camera device.</summary>
public readonly record struct CameraDeviceInfo(
    string DeviceId,
    string DisplayName,
    CameraFacing Facing,
    bool HasTorch);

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
