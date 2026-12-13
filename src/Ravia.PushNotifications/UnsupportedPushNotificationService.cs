namespace Ravia.PushNotifications;

/// <summary>Default no-op <see cref="IPushNotificationService"/> returned when no platform push adapter is registered.</summary>
public sealed class UnsupportedPushNotificationService : IPushNotificationService
{
    /// <summary>Shared singleton instance.</summary>
    public static readonly UnsupportedPushNotificationService Instance = new();

    private UnsupportedPushNotificationService()
    {
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public PushCapabilities Capabilities => default;

    /// <inheritdoc />
    public string? CurrentToken => null;

    /// <inheritdoc />
    public PushPermissionStatus PermissionStatus => PushPermissionStatus.Unavailable;

    /// <inheritdoc />
    public PushForegroundPresentation ForegroundPresentation
    {
        get => PushForegroundPresentation.None;
        set { }
    }

    /// <inheritdoc />
    public ValueTask<PushRegistrationResult> RegisterAsync(
        PushAuthorizationOptions options = PushAuthorizationOptions.Default,
        CancellationToken cancellationToken = default) =>
        new(new PushRegistrationResult(
            PushStatus.Unsupported,
            null,
            PushPermissionStatus.Unavailable,
            "No Ravia.PushNotifications platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<PushPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default) =>
        new(PushPermissionStatus.Unavailable);

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnregisterAsync(CancellationToken cancellationToken = default) =>
        new(new PushOperationResult(PushStatus.Unsupported, "No Ravia.PushNotifications platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<PushOperationResult> SubscribeToTopicAsync(string topic, CancellationToken cancellationToken = default) =>
        new(new PushOperationResult(PushStatus.Unsupported, "No Ravia.PushNotifications platform adapter is registered."));

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnsubscribeFromTopicAsync(string topic, CancellationToken cancellationToken = default) =>
        new(new PushOperationResult(PushStatus.Unsupported, "No Ravia.PushNotifications platform adapter is registered."));

    /// <inheritdoc />
    public PushNotificationTap? TakePendingLaunchNotification() => null;

    /// <inheritdoc />
    public event Action<PushTokenUpdate>? TokenRefreshed
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<PushNotificationMessage>? NotificationReceived
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<PushNotificationTap>? NotificationTapped
    {
        add { }
        remove { }
    }
}
