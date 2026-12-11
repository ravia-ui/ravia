namespace Ravia.Bridge;

/// <summary>Authorization status returned by <see cref="INotifications.RequestPermissionAsync"/>.</summary>
public enum NotificationPermissionStatus : byte
{
    /// <summary>OS granted notification delivery permission.</summary>
    Granted = 0,

    /// <summary>User or OS policy denied notification delivery.</summary>
    Denied = 1,

    /// <summary>Permission has not yet been requested or determined.</summary>
    NotDetermined = 2,

    /// <summary>
    /// Host process is running as an unbundled executable without a platform app bundle identifier
    /// (e.g., macOS <c>UNUserNotificationCenter</c> requires a <c>CFBundleIdentifier</c>).
    /// </summary>
    RequiresAppBundle = 3,

    /// <summary>Notifications are unavailable on the current platform or host.</summary>
    Unavailable = 4,
}

/// <summary>
/// Local notification payload submitted to <see cref="INotifications.ShowAsync"/>.
/// </summary>
/// <param name="Id">Unique notification identifier used for replacement and cancellation.</param>
/// <param name="Title">Primary notification title.</param>
/// <param name="Body">Notification body text.</param>
/// <param name="Subtitle">Optional secondary subtitle.</param>
/// <param name="PlaySound">When <c>true</c> (default), plays the platform default notification sound.</param>
public readonly record struct NotificationRequest(
    string Id,
    string Title,
    string Body,
    string? Subtitle = null,
    bool PlaySound = true);

/// <summary>Delivery status returned by <see cref="INotifications.ShowAsync"/>.</summary>
public enum NotificationStatus : byte
{
    /// <summary>Notification was accepted by the OS notification center.</summary>
    Delivered = 0,

    /// <summary>OS denied notification delivery permission.</summary>
    PermissionDenied = 1,

    /// <summary>Process lacks a required OS app bundle identifier (e.g., unbundled macOS CLI binary).</summary>
    RequiresAppBundle = 2,

    /// <summary>Notifications are unavailable on the current platform or host.</summary>
    Unavailable = 3,

    /// <summary>Request had an empty <see cref="NotificationRequest.Id"/> or <see cref="NotificationRequest.Title"/>.</summary>
    InvalidRequest = 4,

    /// <summary>OS notification center returned an error.</summary>
    Error = 5,
}

/// <summary>
/// Result returned by <see cref="INotifications.ShowAsync"/>.
/// </summary>
/// <param name="Status">Delivery status.</param>
/// <param name="ErrorMessage">Optional diagnostic detail when delivery fails or requires an app bundle.</param>
public readonly record struct NotificationResult(NotificationStatus Status, string? ErrorMessage = null);

/// <summary>
/// NativeAOT-safe local OS notification capability (macOS and iOS <c>UNUserNotificationCenter</c>,
/// and Android <c>NotificationManager</c> with API 26+ channels and API 33+ <c>POST_NOTIFICATIONS</c> permission prompts).
/// </summary>
public interface INotifications
{
    /// <summary>True when native notifications are supported by the active host binary.</summary>
    bool IsSupported { get; }

    /// <summary>Requests notification delivery permission from the OS.</summary>
    ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default);

    /// <summary>Schedules an immediate local notification.</summary>
    ValueTask<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Cancels/removes a pending or delivered notification with identifier <paramref name="id"/>.</summary>
    ValueTask<bool> CancelAsync(string id, CancellationToken cancellationToken = default);
}
