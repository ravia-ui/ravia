using Ravia.PushNotifications;
using Ravia.PushNotifications.Apple;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// PushLab (M8c2b): exercises <see cref="IPushNotificationService"/> registration, redacted token display,
/// topic subscriptions, foreground delivery, and pull-only cold-start tap buffering at <c>0 B</c> steady-state render GC.
/// </summary>
public partial class PushLab
{
    private readonly InMemoryPushNotificationService _simulator = new();
    private IPushNotificationService _live = UnsupportedPushNotificationService.Instance;
    private bool _useSimulator = true;
    private string _liveStatus = "not registered";
    private string _redactedToken = "(none)";
    private string _lastEvent = "ready";
    private PushStatus _lastStatus = PushStatus.Ok;
    private CachedEnumText<PushPermissionStatus> _permText;
    private CachedEnumText<PushStatus> _statusText;
    private string[] _topics = [];
    private string[] _events = [];
    private int _simSeq;

    private IPushNotificationService ActiveService => _useSimulator ? _simulator : _live;

    private string ActiveModeWord => _useSimulator ? "InMemory simulator" : "Live Apple APNs";

    private string TopicsWord => ActiveService.Capabilities.SupportsTopics ? "supported" : "unsupported";

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _live = Bridge.GetPushNotifications();
        _liveStatus = _live switch
        {
            ApplePushNotificationService apple when !apple.IsSupported => "native framework unavailable",
            ApplePushNotificationService apple when !apple.HasAppBundleIdentifier => "unbundled CLI (RequiresAppBundle; simulator active)",
            ApplePushNotificationService => "ApplePushNotificationService (bundled)",
            _ => _live.IsSupported ? _live.GetType().Name : "unavailable (simulator active)",
        };

        _useSimulator = true;
        _simulator.TokenRefreshed += OnTokenRefreshed;
        _simulator.NotificationReceived += OnNotificationReceived;
        _simulator.NotificationTapped += OnNotificationTapped;

        if (_live.IsSupported)
        {
            _live.TokenRefreshed += OnTokenRefreshed;
            _live.NotificationReceived += OnNotificationReceived;
            _live.NotificationTapped += OnNotificationTapped;
        }

        SeedInitialSimulatorState();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _simulator.TokenRefreshed -= OnTokenRefreshed;
        _simulator.NotificationReceived -= OnNotificationReceived;
        _simulator.NotificationTapped -= OnNotificationTapped;

        if (_live.IsSupported)
        {
            _live.TokenRefreshed -= OnTokenRefreshed;
            _live.NotificationReceived -= OnNotificationReceived;
            _live.NotificationTapped -= OnNotificationTapped;
        }
    }

    private void SeedInitialSimulatorState()
    {
        PushRegistrationResult reg = _simulator.RegisterAsync().GetAwaiter().GetResult();
        _lastStatus = reg.Status;
        _redactedToken = PushTokenFormatter.FormatRedactedToken(reg.Token);
        _ = _simulator.SubscribeToTopicAsync("releases").GetAwaiter().GetResult();
        _topics = _simulator.GetSubscribedTopics();
        AppendEvent("seeded simulator token + topic 'releases'");
        _lastEvent = "simulator seeded";
    }

    private void ToggleMode()
    {
        _useSimulator = !_useSimulator;
        _redactedToken = PushTokenFormatter.FormatRedactedToken(ActiveService.CurrentToken);
        _topics = _useSimulator ? _simulator.GetSubscribedTopics() : [];
        _lastEvent = _useSimulator ? "switched to InMemory simulator" : "switched to live APNs adapter";
        StateHasChanged();
    }

    private async void RegisterAsync()
    {
        PushRegistrationResult res = await ActiveService.RegisterAsync();
        _lastStatus = res.Status;
        _redactedToken = PushTokenFormatter.FormatRedactedToken(res.Token ?? ActiveService.CurrentToken);
        _lastEvent = res.Status == PushStatus.Ok ? "registered" : res.ErrorMessage ?? $"status {res.Status}";
        AppendEvent($"register -> {res.Status}");
        StateHasChanged();
    }

    private async void UnregisterAsync()
    {
        PushOperationResult res = await ActiveService.UnregisterAsync();
        _lastStatus = res.Status;
        _redactedToken = PushTokenFormatter.FormatRedactedToken(ActiveService.CurrentToken);
        _topics = _useSimulator ? _simulator.GetSubscribedTopics() : [];
        _lastEvent = res.Status == PushStatus.Ok ? "unregistered" : res.ErrorMessage ?? $"status {res.Status}";
        AppendEvent($"unregister -> {res.Status}");
        StateHasChanged();
    }

    private async void SubscribeNewsAsync()
    {
        PushOperationResult res = await ActiveService.SubscribeToTopicAsync("news");
        _lastStatus = res.Status;
        _topics = _useSimulator ? _simulator.GetSubscribedTopics() : [];
        _lastEvent = res.Status == PushStatus.Ok ? "subscribed 'news'" : res.ErrorMessage ?? $"status {res.Status}";
        AppendEvent($"subscribe news -> {res.Status}");
        StateHasChanged();
    }

    private async void UnsubscribeNewsAsync()
    {
        PushOperationResult res = await ActiveService.UnsubscribeFromTopicAsync("news");
        _lastStatus = res.Status;
        _topics = _useSimulator ? _simulator.GetSubscribedTopics() : [];
        _lastEvent = res.Status == PushStatus.Ok ? "unsubscribed 'news'" : res.ErrorMessage ?? $"status {res.Status}";
        AppendEvent($"unsubscribe news -> {res.Status}");
        StateHasChanged();
    }

    private void SimulateForegroundPush()
    {
        _simSeq++;
        string json = $"{{\"messageId\":\"fg_{_simSeq}\",\"aps\":{{\"alert\":{{\"title\":\"Release {_simSeq}\",\"body\":\"Ravia push delivery ok\"}}}},\"route\":\"/store\"}}";
        if (PushPayloadParser.TryParse(json, out PushNotificationMessage msg, out _))
        {
            _simulator.SimulateNotificationReceived(msg);
        }
    }

    private void SimulateColdStartTap()
    {
        _simSeq++;
        string json = $"{{\"messageId\":\"tap_{_simSeq}\",\"aps\":{{\"alert\":{{\"title\":\"Order #{_simSeq}\",\"body\":\"Tap to inspect receipt\"}}}},\"route\":\"/orders/{_simSeq}\"}}";
        if (PushPayloadParser.TryParseTap(json, isColdStart: true, out PushNotificationTap tap, out _))
        {
            _simulator.SimulateNotificationTap(tap);
        }
    }

    private void TakePendingTap()
    {
        PushNotificationTap? tap = ActiveService.TakePendingLaunchNotification();
        _lastEvent = tap is { } found
            ? $"pulled tap {found.Message.MessageId ?? "(no-id)"}"
            : "no pending launch tap in buffer";
        AppendEvent(_lastEvent);
        StateHasChanged();
    }

    private void OnTokenRefreshed(PushTokenUpdate update)
    {
        _redactedToken = PushTokenFormatter.FormatRedactedToken(update.Token);
        AppendEvent($"token refreshed ({_redactedToken})");
        StateHasChanged();
    }

    private void OnNotificationReceived(PushNotificationMessage message)
    {
        _lastEvent = $"received: {message.Title ?? "(silent)"}";
        AppendEvent($"recv {message.MessageId}: {message.Title ?? "(silent)"}");
        StateHasChanged();
    }

    private void OnNotificationTapped(PushNotificationTap tap)
    {
        _lastEvent = $"tapped: {tap.Message.Title ?? tap.Message.MessageId ?? "(tap)"}";
        AppendEvent($"tap {tap.Message.MessageId} (cold={tap.IsColdStart})");
        StateHasChanged();
    }

    private void AppendEvent(string entry)
    {
        const int MaxRows = 6;
        int count = Math.Min(_events.Length + 1, MaxRows);
        var next = new string[count];
        next[0] = entry;
        for (int i = 1; i < count; i++)
        {
            next[i] = _events[i - 1];
        }

        _events = next;
    }
}
