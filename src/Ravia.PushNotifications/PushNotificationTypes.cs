namespace Ravia.PushNotifications;

/// <summary>Underlying remote push notification transport.</summary>
public enum PushPlatform : byte
{
    /// <summary>Unknown or unsupported platform.</summary>
    Unknown = 0,

    /// <summary>Apple Push Notification service (APNs on iOS and macOS).</summary>
    AppleApns = 1,

    /// <summary>Firebase Cloud Messaging (FCM on Android).</summary>
    AndroidFcm = 2,

    /// <summary>Deterministic in-memory simulator.</summary>
    InMemory = 3,
}

/// <summary>OS notification authorization state reported by <see cref="IPushNotificationService"/>.</summary>
public enum PushPermissionStatus : byte
{
    /// <summary>User has not yet been prompted for notification permission.</summary>
    NotDetermined = 0,

    /// <summary>Notifications are authorized by the user.</summary>
    Authorized = 1,

    /// <summary>Provisional quiet notifications are authorized (Apple iOS/macOS).</summary>
    Provisional = 2,

    /// <summary>Notifications are denied or disabled in OS settings.</summary>
    Denied = 3,

    /// <summary>Notification authorization cannot be queried on this host.</summary>
    Unavailable = 4,
}

/// <summary>Outcome status returned by <see cref="IPushNotificationService"/> operations.</summary>
public enum PushStatus : byte
{
    /// <summary>Operation succeeded.</summary>
    Ok = 0,

    /// <summary>User denied or disabled OS notification permissions.</summary>
    PermissionDenied = 1,

    /// <summary>Push SDK or Firebase configuration (<c>google-services.json</c>) is not configured.</summary>
    NotConfigured = 2,

    /// <summary>macOS process is running unbundled without a <c>CFBundleIdentifier</c>.</summary>
    RequiresAppBundle = 3,

    /// <summary>Topic name violates FCM topic syntax (<c>^[a-zA-Z0-9\-_.~%]{1,900}$</c>).</summary>
    InvalidTopic = 4,

    /// <summary>Request arguments were invalid.</summary>
    InvalidRequest = 5,

    /// <summary>Network or push service connectivity error.</summary>
    NetworkError = 6,

    /// <summary>Remote registration timed out waiting for a platform device token.</summary>
    TimedOut = 7,

    /// <summary>Operation or transport is unsupported on this platform (e.g. topics on APNs).</summary>
    Unsupported = 8,

    /// <summary>Unexpected platform or bridge failure.</summary>
    Failed = 9,
}

/// <summary>Notification authorization options requested during <see cref="IPushNotificationService.RegisterAsync"/>.</summary>
[Flags]
public enum PushAuthorizationOptions : byte
{
    /// <summary>No alert/sound/badge authorization requested (silent push only).</summary>
    None = 0,

    /// <summary>Request alert/banner display permission.</summary>
    Alert = 1 << 0,

    /// <summary>Request notification sound permission.</summary>
    Sound = 1 << 1,

    /// <summary>Request app icon badge permission.</summary>
    Badge = 1 << 2,

    /// <summary>Request Apple provisional quiet authorization.</summary>
    Provisional = 1 << 3,

    /// <summary>Standard alert, sound, and badge permissions.</summary>
    Default = Alert | Sound | Badge,
}

/// <summary>Presentation style for remote push notifications arriving while the app is in the foreground.</summary>
[Flags]
public enum PushForegroundPresentation : byte
{
    /// <summary>Do not display OS foreground UI; handle silently in-app.</summary>
    None = 0,

    /// <summary>Display a foreground banner.</summary>
    Banner = 1 << 0,

    /// <summary>Show the notification in Notification Center.</summary>
    List = 1 << 1,

    /// <summary>Play the notification sound.</summary>
    Sound = 1 << 2,

    /// <summary>Update the app icon badge.</summary>
    Badge = 1 << 3,

    /// <summary>Default foreground presentation (banner, list, and sound).</summary>
    Default = Banner | List | Sound,
}

/// <summary>Platform capability descriptor reported by <see cref="IPushNotificationService.Capabilities"/>.</summary>
/// <param name="Platform">Underlying push transport.</param>
/// <param name="SupportsTopics">True on Android FCM; false on Apple APNs.</param>
/// <param name="SupportsForegroundPresentation">True when foreground presentation options can be configured.</param>
/// <param name="SupportsSilentBackground">True when silent data/background push delivery is supported.</param>
/// <param name="SupportsProvisionalAuthorization">True when provisional authorization is supported (Apple).</param>
public readonly record struct PushCapabilities(
    PushPlatform Platform,
    bool SupportsTopics,
    bool SupportsForegroundPresentation,
    bool SupportsSilentBackground,
    bool SupportsProvisionalAuthorization);

/// <summary>Result returned by <see cref="IPushNotificationService.RegisterAsync"/>.</summary>
public readonly record struct PushRegistrationResult(
    PushStatus Status,
    string? Token = null,
    PushPermissionStatus PermissionStatus = PushPermissionStatus.NotDetermined,
    string? ErrorMessage = null);

/// <summary>Event payload emitted when a platform push token is issued or rotated.</summary>
public readonly record struct PushTokenUpdate(
    string Token,
    PushPlatform Platform,
    DateTimeOffset ReceivedAtUtc);

/// <summary>Normalized remote push notification message parsed from an APNs or FCM payload.</summary>
public sealed record PushNotificationMessage(
    string? MessageId,
    string? Title,
    string? Body,
    string? Subtitle,
    string? Category,
    int? Badge,
    string? Sound,
    bool IsSilent,
    IReadOnlyDictionary<string, string> Data,
    string RawPayloadJson,
    DateTimeOffset ReceivedAtUtc);

/// <summary>Event payload emitted when the user taps a remote push notification.</summary>
/// <param name="Message">Parsed notification payload.</param>
/// <param name="ActionIdentifier">Optional action identifier (e.g., default tap action).</param>
/// <param name="IsColdStart">True when the tap launched the app from a terminated state.</param>
public readonly record struct PushNotificationTap(
    PushNotificationMessage Message,
    string? ActionIdentifier,
    bool IsColdStart);

/// <summary>Result returned by unregister and topic subscription operations.</summary>
public readonly record struct PushOperationResult(
    PushStatus Status,
    string? ErrorMessage = null);
