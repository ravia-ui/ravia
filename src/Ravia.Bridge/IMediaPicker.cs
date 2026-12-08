namespace Ravia.Bridge;

/// <summary>Media asset category requested from <see cref="IMediaPicker"/>.</summary>
public enum MediaKind : byte
{
    /// <summary>Still photographs / images.</summary>
    Photo = 0,

    /// <summary>Video recordings / clips.</summary>
    Video = 1,

    /// <summary>
    /// Either photos or videos where supported by the active platform picker (e.g., macOS).
    /// Backends without a combined photo+video OS API return <see cref="MediaPickerStatus.Unavailable"/>
    /// rather than silently narrowing to photos.
    /// </summary>
    Any = 2,
}

/// <summary>
/// Configuration options for <see cref="IMediaPicker.PickAsync"/> and <see cref="IMediaPicker.CaptureAsync"/>.
/// </summary>
/// <param name="Kind">Desired media asset kind (defaults to <see cref="MediaKind.Photo"/>).</param>
/// <param name="Title">Optional picker dialog title.</param>
/// <param name="AllowMultiple">When <c>true</c>, permits selecting multiple media items in <see cref="IMediaPicker.PickAsync"/>.</param>
public readonly record struct MediaPickerOptions(
    MediaKind Kind = MediaKind.Photo,
    string? Title = null,
    bool AllowMultiple = false);

/// <summary>Outcome status returned by <see cref="IMediaPicker"/> operations.</summary>
public enum MediaPickerStatus : byte
{
    /// <summary>One or more media items were picked or captured.</summary>
    Picked = 0,

    /// <summary>User cancelled the picker/camera or the operation was cancelled.</summary>
    Cancelled = 1,

    /// <summary>Media picking or camera capture is unavailable on this platform or device.</summary>
    Unavailable = 2,

    /// <summary>Required camera or photo-library permission was denied.</summary>
    PermissionDenied = 3,

    /// <summary>Platform picker or capture operation failed.</summary>
    Error = 4,
}

/// <summary>
/// Single picked or captured media item returned by <see cref="IMediaPicker"/>.
/// </summary>
/// <param name="FilePath">Local filesystem path (or platform content URI when applicable).</param>
/// <param name="ContentType">Optional MIME content type (e.g., <c>"image/jpeg"</c>, <c>"video/mp4"</c>).</param>
/// <param name="FileName">Optional display file name.</param>
public readonly record struct MediaPickerItem(
    string FilePath,
    string? ContentType = null,
    string? FileName = null);

/// <summary>
/// Outcome returned by <see cref="IMediaPicker.PickAsync"/> and <see cref="IMediaPicker.CaptureAsync"/>.
/// </summary>
/// <param name="Status">Outcome status.</param>
/// <param name="Items">Picked or captured items (empty unless <see cref="Status"/> is <see cref="MediaPickerStatus.Picked"/>).</param>
/// <param name="ErrorMessage">Optional diagnostic detail on failure.</param>
public readonly record struct MediaPickerResult(
    MediaPickerStatus Status,
    MediaPickerItem[] Items,
    string? ErrorMessage = null)
{
    /// <summary>Shared cancelled result with an empty items array.</summary>
    public static readonly MediaPickerResult Cancelled = new(MediaPickerStatus.Cancelled, Array.Empty<MediaPickerItem>());

    /// <summary>First picked/captured item, or <c>null</c> when none.</summary>
    public MediaPickerItem? FirstItem =>
        Status == MediaPickerStatus.Picked && Items is { Length: > 0 } ? Items[0] : null;

    /// <summary>Creates a confirmed result carrying <paramref name="items"/>.</summary>
    public static MediaPickerResult Picked(params MediaPickerItem[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Length == 0 ? Cancelled : new MediaPickerResult(MediaPickerStatus.Picked, items);
    }
}

/// <summary>
/// NativeAOT-safe platform photo/video library picker and camera capture capability.
/// </summary>
public interface IMediaPicker
{
    /// <summary>True when picking existing photos/videos is supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>True when live camera photo/video capture is supported on the active host.</summary>
    bool IsCaptureSupported { get; }

    /// <summary>Presents the platform media picker for photos/videos.</summary>
    ValueTask<MediaPickerResult> PickAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default);

    /// <summary>Launches the system camera to capture a photo or video.</summary>
    ValueTask<MediaPickerResult> CaptureAsync(
        MediaPickerOptions options = default,
        CancellationToken cancellationToken = default);
}
