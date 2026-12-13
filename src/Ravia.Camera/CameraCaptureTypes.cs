namespace Ravia.Camera;

/// <summary>Kind of logical camera device reported by <see cref="ICameraService.GetAvailableDevices"/>.</summary>
public enum CameraLensKind : byte
{
    /// <summary>Unknown (no focal-length metadata was readable).</summary>
    Unknown = 0,

    /// <summary>Wide-angle primary lens (~20–40 mm equivalent).</summary>
    Wide = 1,

    /// <summary>Ultra-wide lens (&lt; 20 mm equivalent).</summary>
    UltraWide = 2,

    /// <summary>Telephoto lens (≥ 40 mm equivalent).</summary>
    Telephoto = 3,

    /// <summary>Apple TrueDepth front camera.</summary>
    TrueDepth = 4,

    /// <summary>External USB or Continuity camera.</summary>
    External = 5,

    /// <summary>Virtual (logical multi-camera) device that switches constituent lenses automatically.</summary>
    Virtual = 6,
}

/// <summary>Capture outputs requested for a camera session (in addition to the always-on preview).</summary>
[Flags]
public enum CameraCaptureModes : byte
{
    /// <summary>Preview (and optional barcode scanning) only.</summary>
    Preview = 0,

    /// <summary>Still photo capture via <see cref="ICameraSession.CapturePhotoAsync"/>.</summary>
    Photo = 1,

    /// <summary>Video recording via <see cref="ICameraSession.StartRecordingAsync"/>.</summary>
    Video = 2,
}

/// <summary>Capabilities reported by an active <see cref="ICameraSession"/>.</summary>
[Flags]
public enum CameraCapabilities : ushort
{
    /// <summary>No capture capabilities (legacy preview-only sessions).</summary>
    None = 0,

    /// <summary>Still photos can be captured.</summary>
    Photo = 1,

    /// <summary>Video can be recorded.</summary>
    Video = 2,

    /// <summary>Video recordings can include a microphone audio track.</summary>
    VideoWithAudio = 4,

    /// <summary><see cref="ICameraSession.SwitchDeviceAsync"/> switches lenses without recreating the session.</summary>
    LensSwitching = 8,

    /// <summary>The active device has a flash usable for stills.</summary>
    Flash = 16,

    /// <summary>Barcode scanning keeps running while capture outputs are configured (never on Android).</summary>
    BarcodeWithCapture = 32,
}

/// <summary>Flash behaviour for a still capture.</summary>
public enum CameraFlashMode : byte
{
    /// <summary>Never fire the flash.</summary>
    Off = 0,

    /// <summary>Always fire the flash.</summary>
    On = 1,

    /// <summary>Let the camera decide from scene brightness.</summary>
    Auto = 2,
}

/// <summary>Encoded still image format.</summary>
public enum CameraPhotoFormat : byte
{
    /// <summary>JPEG (<c>.jpg</c>), supported everywhere.</summary>
    Jpeg = 0,

    /// <summary>HEIF/HEIC (<c>.heic</c>) where supported (Apple); other platforms fall back to JPEG.</summary>
    Heif = 1,
}

/// <summary>Video encoding quality preset (bitrate and, on Apple, codec choice).</summary>
public enum CameraVideoQuality : byte
{
    /// <summary>Low bitrate (≈ 2 Mbit/s).</summary>
    Low = 0,

    /// <summary>Medium bitrate (≈ 6 Mbit/s).</summary>
    Medium = 1,

    /// <summary>High bitrate (≈ 12 Mbit/s; HEVC on Apple when supported).</summary>
    High = 2,
}

/// <summary>Outcome of a capture operation.</summary>
public enum CameraCaptureStatus : byte
{
    /// <summary>The operation succeeded.</summary>
    Succeeded = 0,

    /// <summary>The session (or platform adapter) does not support the operation for the configured modes.</summary>
    Unsupported = 1,

    /// <summary>The session is not running.</summary>
    NotRunning = 2,

    /// <summary>Another capture of the same kind is already in progress.</summary>
    Busy = 3,

    /// <summary>The OS denied camera or microphone permission.</summary>
    PermissionDenied = 4,

    /// <summary>Recording with audio was requested while another client (e.g. <c>Ravia.Audio</c>) owns the microphone.</summary>
    MicrophoneBusy = 5,

    /// <summary>The platform reported an error (see the result's error message).</summary>
    Failed = 6,

    /// <summary>The operation was cancelled.</summary>
    Cancelled = 7,
}

/// <summary>Why a recording ended.</summary>
public enum CameraRecordingStopReason : byte
{
    /// <summary>Not stopped (or unknown).</summary>
    None = 0,

    /// <summary><see cref="ICameraSession.StopRecordingAsync"/> was called.</summary>
    Requested = 1,

    /// <summary><see cref="CameraRecordingOptions.MaxDuration"/> elapsed.</summary>
    MaxDurationReached = 2,

    /// <summary><see cref="CameraRecordingOptions.MaxFileSizeBytes"/> was reached.</summary>
    MaxFileSizeReached = 3,

    /// <summary>The session stopped, was switched, backgrounded or interrupted by the OS.</summary>
    Interrupted = 4,

    /// <summary>The writer or encoder failed.</summary>
    Error = 5,
}

/// <summary>Options for <see cref="ICameraSession.CapturePhotoAsync"/>.</summary>
/// <param name="Format">Encoded image format.</param>
/// <param name="Quality">Compression quality in <c>[0, 1]</c> (default <c>0.9</c>; <c>0</c> also means the default).</param>
/// <param name="Flash">Flash behaviour.</param>
/// <param name="OutputPath">Destination file; <c>null</c> writes to <c>&lt;CacheDirectory&gt;/ravia-camera/</c>.</param>
public readonly record struct CameraPhotoOptions(
    CameraPhotoFormat Format = CameraPhotoFormat.Jpeg,
    float Quality = 0.9f,
    CameraFlashMode Flash = CameraFlashMode.Off,
    string? OutputPath = null);

/// <summary>Result of <see cref="ICameraSession.CapturePhotoAsync"/>. Images are always written to a file, never returned as a managed buffer.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="FilePath">Written file on success.</param>
/// <param name="Width">Encoded width in pixels.</param>
/// <param name="Height">Encoded height in pixels.</param>
/// <param name="Orientation">Orientation recorded for the image.</param>
/// <param name="ErrorMessage">Platform error detail on failure.</param>
public sealed record CameraPhotoResult(
    CameraCaptureStatus Status,
    string? FilePath,
    int Width,
    int Height,
    CameraFrameOrientation Orientation,
    string? ErrorMessage = null);

/// <summary>Options for <see cref="ICameraSession.StartRecordingAsync"/>.</summary>
/// <param name="OutputPath">Destination <c>.mp4</c>; <c>null</c> writes to <c>&lt;CacheDirectory&gt;/ravia-camera/</c>.</param>
/// <param name="IncludeAudio">Record a microphone track (acquires <c>MicrophoneArbiter</c>; requires microphone permission).</param>
/// <param name="MaxDuration">Auto-stop after this duration (<see cref="TimeSpan.Zero"/> = unlimited).</param>
/// <param name="MaxFileSizeBytes">Auto-stop at this file size (<c>0</c> = unlimited).</param>
/// <param name="Quality">Bitrate/codec preset.</param>
public readonly record struct CameraRecordingOptions(
    string? OutputPath = null,
    bool IncludeAudio = true,
    TimeSpan MaxDuration = default,
    long MaxFileSizeBytes = 0,
    CameraVideoQuality Quality = CameraVideoQuality.High);

/// <summary>Result delivered by <see cref="ICameraSession.StopRecordingAsync"/> and <see cref="ICameraSession.RecordingCompleted"/>.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="FilePath">Finished <c>.mp4</c> on success.</param>
/// <param name="Duration">Recorded media duration.</param>
/// <param name="StopReason">Why the recording ended.</param>
/// <param name="DroppedFrames">Frames dropped because the encoder could not keep up (Apple back-pressure).</param>
/// <param name="ErrorMessage">Platform error detail on failure.</param>
public sealed record CameraRecordingResult(
    CameraCaptureStatus Status,
    string? FilePath,
    TimeSpan Duration,
    CameraRecordingStopReason StopReason,
    int DroppedFrames = 0,
    string? ErrorMessage = null);
