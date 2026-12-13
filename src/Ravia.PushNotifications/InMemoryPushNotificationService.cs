using System.Globalization;

namespace Ravia.PushNotifications;

/// <summary>
/// Deterministic in-memory <see cref="IPushNotificationService"/> test double and desktop simulator.
/// Exercises authorization, token issuance/rotation, topic subscriptions, foreground/silent delivery,
/// and pull-only cold-start tap buffering via <see cref="PushLaunchTapBuffer"/>.
/// </summary>
public sealed class InMemoryPushNotificationService : IPushNotificationService
{
    private readonly Lock _lock = new();
    private readonly HashSet<string> _topics = new(StringComparer.Ordinal);
    private readonly PushLaunchTapBuffer _launchTaps = new();
    private readonly Func<DateTimeOffset> _clock;
    private long _tokenCounter;
    private string? _currentToken;
    private PushPermissionStatus _permissionStatus = PushPermissionStatus.NotDetermined;
    private PushForegroundPresentation _foregroundPresentation = PushForegroundPresentation.Default;

    /// <summary>Creates an <see cref="InMemoryPushNotificationService"/> with an optional deterministic UTC clock.</summary>
    public InMemoryPushNotificationService(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public PushCapabilities Capabilities { get; set; } = new(
        Platform: PushPlatform.InMemory,
        SupportsTopics: true,
        SupportsForegroundPresentation: true,
        SupportsSilentBackground: true,
        SupportsProvisionalAuthorization: true);

    /// <inheritdoc />
    public string? CurrentToken
    {
        get
        {
            lock (_lock)
            {
                return _currentToken;
            }
        }
    }

    /// <inheritdoc />
    public PushPermissionStatus PermissionStatus
    {
        get
        {
            lock (_lock)
            {
                return _permissionStatus;
            }
        }
    }

    /// <inheritdoc />
    public PushForegroundPresentation ForegroundPresentation
    {
        get
        {
            lock (_lock)
            {
                return _foregroundPresentation;
            }
        }
        set
        {
            lock (_lock)
            {
                _foregroundPresentation = value;
            }
        }
    }

    /// <summary>Simulated status returned by the next <see cref="RegisterAsync"/> call (defaults to <see cref="PushStatus.Ok"/>).</summary>
    public PushStatus NextRegistrationStatus { get; set; } = PushStatus.Ok;

    /// <summary>Simulated permission granted when <see cref="RegisterAsync"/> succeeds (defaults to <see cref="PushPermissionStatus.Authorized"/>).</summary>
    public PushPermissionStatus SimulatedPermissionOnRegister { get; set; } = PushPermissionStatus.Authorized;

    /// <summary>Returns a snapshot of currently subscribed topics.</summary>
    public string[] GetSubscribedTopics()
    {
        lock (_lock)
        {
            return _topics.Count == 0 ? [] : [.. _topics];
        }
    }

    /// <inheritdoc />
    public event Action<PushTokenUpdate>? TokenRefreshed;

    /// <inheritdoc />
    public event Action<PushNotificationMessage>? NotificationReceived;

    /// <inheritdoc />
    public event Action<PushNotificationTap>? NotificationTapped;

    /// <inheritdoc />
    public ValueTask<PushRegistrationResult> RegisterAsync(
        PushAuthorizationOptions options = PushAuthorizationOptions.Default,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        PushStatus nextStatus = NextRegistrationStatus;
        if (nextStatus == PushStatus.PermissionDenied)
        {
            lock (_lock)
            {
                _permissionStatus = PushPermissionStatus.Denied;
            }

            return new(new PushRegistrationResult(PushStatus.PermissionDenied, null, PushPermissionStatus.Denied, "Push permission denied."));
        }

        if (nextStatus != PushStatus.Ok)
        {
            return new(new PushRegistrationResult(nextStatus, null, PermissionStatus, $"Simulated registration status: {nextStatus}"));
        }

        PushPermissionStatus granted = (options & PushAuthorizationOptions.Provisional) != 0 &&
                                       SimulatedPermissionOnRegister == PushPermissionStatus.Authorized
            ? PushPermissionStatus.Provisional
            : SimulatedPermissionOnRegister;
        long seq = Interlocked.Increment(ref _tokenCounter);
        string token = $"sim_push_token_{seq.ToString("x12", CultureInfo.InvariantCulture)}";
        DateTimeOffset now = _clock();

        lock (_lock)
        {
            _permissionStatus = granted;
            _currentToken = token;
        }

        TokenRefreshed?.Invoke(new PushTokenUpdate(token, Capabilities.Platform, now));
        return new(new PushRegistrationResult(PushStatus.Ok, token, granted));
    }

    /// <inheritdoc />
    public ValueTask<PushPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new(PermissionStatus);
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnregisterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            _currentToken = null;
            _topics.Clear();
        }

        return new(new PushOperationResult(PushStatus.Ok));
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> SubscribeToTopicAsync(string topic, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Capabilities.SupportsTopics)
        {
            return new(new PushOperationResult(PushStatus.Unsupported, "Push topics are not supported by this transport."));
        }

        if (!PushTopicValidator.TryValidate(topic, out string? error))
        {
            return new(new PushOperationResult(PushStatus.InvalidTopic, error));
        }

        lock (_lock)
        {
            _ = _topics.Add(topic);
        }

        return new(new PushOperationResult(PushStatus.Ok));
    }

    /// <inheritdoc />
    public ValueTask<PushOperationResult> UnsubscribeFromTopicAsync(string topic, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Capabilities.SupportsTopics)
        {
            return new(new PushOperationResult(PushStatus.Unsupported, "Push topics are not supported by this transport."));
        }

        if (!PushTopicValidator.TryValidate(topic, out string? error))
        {
            return new(new PushOperationResult(PushStatus.InvalidTopic, error));
        }

        lock (_lock)
        {
            _ = _topics.Remove(topic);
        }

        return new(new PushOperationResult(PushStatus.Ok));
    }

    /// <inheritdoc />
    public PushNotificationTap? TakePendingLaunchNotification() =>
        _launchTaps.TryTakeNext(out PushNotificationTap tap) ? tap : null;

    /// <summary>Simulates a platform token rotation and raises <see cref="TokenRefreshed"/>.</summary>
    public void SimulateTokenRefresh(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        lock (_lock)
        {
            _currentToken = token;
        }

        TokenRefreshed?.Invoke(new PushTokenUpdate(token, Capabilities.Platform, _clock()));
    }

    /// <summary>Simulates an incoming foreground or silent push notification and raises <see cref="NotificationReceived"/>.</summary>
    public void SimulateNotificationReceived(PushNotificationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        NotificationReceived?.Invoke(message);
    }

    /// <summary>
    /// Simulates a user tapping a notification. If <see cref="NotificationTapped"/> has subscribers, delivers directly
    /// (deduplicated); otherwise queues into <see cref="PushLaunchTapBuffer"/> for explicit pull via
    /// <see cref="TakePendingLaunchNotification"/>.
    /// </summary>
    public void SimulateNotificationTap(PushNotificationTap tap)
    {
        Action<PushNotificationTap>? handlers = NotificationTapped;
        if (handlers is not null)
        {
            if (_launchTaps.TryMarkDelivered(tap))
            {
                handlers.Invoke(tap);
            }
        }
        else
        {
            _ = _launchTaps.TryEnqueue(tap);
        }
    }
}
