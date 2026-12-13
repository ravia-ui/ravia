namespace Ravia.PushNotifications;

/// <summary>
/// Opt-in remote push notifications contract backed by Apple APNs (<c>Ravia.PushNotifications.Apple</c>),
/// Android Firebase Cloud Messaging (<c>Ravia.PushNotifications.Android</c>), or
/// <see cref="InMemoryPushNotificationService"/> in tests.
/// </summary>
public interface IPushNotificationService
{
    /// <summary>True when a remote push notification adapter is available on this host.</summary>
    bool IsSupported { get; }

    /// <summary>Capabilities reported by the active push adapter.</summary>
    PushCapabilities Capabilities { get; }

    /// <summary>Most recently obtained push device token, or <c>null</c> if unregistered.</summary>
    string? CurrentToken { get; }

    /// <summary>Latest known OS notification authorization status.</summary>
    PushPermissionStatus PermissionStatus { get; }

    /// <summary>Configured foreground presentation options for incoming remote push notifications.</summary>
    PushForegroundPresentation ForegroundPresentation { get; set; }

    /// <summary>Requests OS notification permission (when applicable) and registers for a remote push token.</summary>
    ValueTask<PushRegistrationResult> RegisterAsync(
        PushAuthorizationOptions options = PushAuthorizationOptions.Default,
        CancellationToken cancellationToken = default);

    /// <summary>Queries the current OS notification permission status without prompting the user.</summary>
    ValueTask<PushPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Unregisters from remote push notifications and clears <see cref="CurrentToken"/>.</summary>
    ValueTask<PushOperationResult> UnregisterAsync(CancellationToken cancellationToken = default);

    /// <summary>Subscribes the device to a push topic (supported on Android FCM; returns <see cref="PushStatus.Unsupported"/> on APNs).</summary>
    ValueTask<PushOperationResult> SubscribeToTopicAsync(string topic, CancellationToken cancellationToken = default);

    /// <summary>Unsubscribes the device from a push topic (supported on Android FCM; returns <see cref="PushStatus.Unsupported"/> on APNs).</summary>
    ValueTask<PushOperationResult> UnsubscribeFromTopicAsync(string topic, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dequeues the next buffered cold-start or unsubscribed notification tap (if any) without re-entrancy on
    /// <see cref="NotificationTapped"/> subscription.
    /// </summary>
    PushNotificationTap? TakePendingLaunchNotification();

    /// <summary>Raised on the UI thread when a device push token is issued or refreshed.</summary>
    event Action<PushTokenUpdate>? TokenRefreshed;

    /// <summary>Raised on the UI thread when a remote push notification arrives in the foreground or silently in the background.</summary>
    event Action<PushNotificationMessage>? NotificationReceived;

    /// <summary>Raised on the UI thread when the user taps a remote push notification.</summary>
    event Action<PushNotificationTap>? NotificationTapped;
}
