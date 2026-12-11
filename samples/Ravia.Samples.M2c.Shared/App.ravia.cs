using Ravia.Bridge;
using Ravia.RichText;

namespace Ravia.Samples.M2c.Shared;

/// <summary>Shared cross-platform M2c mobile, multiline IME, notifications, and haptics showcase component.</summary>
public partial class App
{
    private readonly List<ChatMessage> _messages = CreateInitialFeed();
    private string _draftMessage = string.Empty;
    private string _multilineNotes = string.Empty;
    private string _statusLine = "Active — 0 native overlays allocated while unfocused.";
    private RichDocument? _richNotes;
    private bool _showRichComposer;
    private int _sentCount;
    private int _notificationCount;
    private int _nextMessageId = 21;

    private static List<ChatMessage> CreateInitialFeed()
    {
        var items = new List<ChatMessage>(24);
        // Stored newest-first for Tailwind `flex-col-reverse` (index 0 anchors at the bottom).
        for (int i = 20; i >= 1; i--)
        {
            items.Add(new ChatMessage(
                Id: i,
                Body: $"Feed item #{i} — 120 Hz zero-GC mobile scroll & safe-area layout",
                IsUser: false));
        }

        return items;
    }

    private RichDocument EnsureRichDocument() =>
        _richNotes ??= RichDocument.FromMarkdown(
            "**Mobile Rich Notes** — tap on iOS or Android to open the soft-keyboard IME.\n" +
            "- Inline **bold**, *italic*, and `code` spans stay live at 120 Hz");

    private void TriggerSelectionHaptic()
    {
        bool fired = Bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
        _statusLine = fired ? "Haptic triggered: Selection" : "Haptics unavailable on this host.";
        StateHasChanged();
    }

    private void TriggerLightHaptic()
    {
        bool fired = Bridge.Haptics.Trigger(HapticFeedbackKind.ImpactLight);
        _statusLine = fired ? "Haptic triggered: ImpactLight" : "Haptics unavailable on this host.";
        StateHasChanged();
    }

    private void TriggerSuccessHaptic()
    {
        bool fired = Bridge.Haptics.Trigger(HapticFeedbackKind.Success);
        _statusLine = fired ? "Haptic triggered: Success" : "Haptics unavailable on this host.";
        StateHasChanged();
    }

    private void SendLocalNotification() => RunAsync(SendLocalNotificationAsync);

    private async Task SendLocalNotificationAsync()
    {
        NotificationPermissionStatus permission = await Bridge.Notifications.RequestPermissionAsync();
        if (permission != NotificationPermissionStatus.Granted)
        {
            _statusLine = $"Notification permission: {permission}";
            StateHasChanged();
            return;
        }

        int seq = ++_notificationCount;
        string body = string.IsNullOrWhiteSpace(_multilineNotes)
            ? $"Local notification #{seq} from Ravia UI M2c showcase."
            : _multilineNotes.Trim();
        NotificationResult result = await Bridge.Notifications.ShowAsync(new NotificationRequest(
            Id: $"ravia-m2c-{seq}",
            Title: "Ravia UI Showcase",
            Body: body,
            Subtitle: "Mobile & Desktop Bridge"));
        _statusLine = string.IsNullOrEmpty(result.ErrorMessage)
            ? $"Notification #{seq}: {result.Status}"
            : $"Notification #{seq}: {result.Status} ({result.ErrorMessage})";
        StateHasChanged();
    }

    private void ToggleRichComposer()
    {
        _showRichComposer = !_showRichComposer;
        _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
        _statusLine = _showRichComposer
            ? "RichTextEditor mounted — tap any block to activate mobile soft-keyboard IME."
            : "RichTextEditor hidden.";
        StateHasChanged();
    }

    private void HandleMultilineNotesInput(in UiEvent e)
    {
        _multilineNotes = GetInputText(in e);
        StateHasChanged();
    }

    private void HandleRichNotesChanged()
    {
        RichDocument doc = EnsureRichDocument();
        _statusLine = $"Rich notes updated ({doc.BlockCount} blocks).";
        StateHasChanged();
    }

    private void SimulateMemoryTrim()
    {
        TrimImageCache(aggressive: true);
        _statusLine = "Aggressive GPU image cache trim requested.";
        StateHasChanged();
    }

    private void HandleMessageInput(in UiEvent e)
    {
        _draftMessage = GetInputText(in e);
        StateHasChanged();
    }

    private void HandleSend()
    {
        string trimmed = _draftMessage.Trim();
        if (trimmed.Length == 0)
        {
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Warning);
            _statusLine = "Enter a message before sending.";
        }
        else
        {
            _sentCount++;
            _messages.Insert(0, new ChatMessage(_nextMessageId++, trimmed, IsUser: true));
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Success);
            _statusLine = $"Sent #{_sentCount}: {trimmed}";
            _draftMessage = string.Empty;
        }

        StateHasChanged();
    }

    private readonly record struct ChatMessage(int Id, string Body, bool IsUser);

    /// <inheritdoc />
    protected override void OnLifecycleChanged(AppLifecycleState state)
    {
        _statusLine = $"Lifecycle transitioned: {state}";
        StateHasChanged();
    }

    /// <inheritdoc />
    protected override void OnMemoryPressure(MemoryPressureLevel level)
    {
        _statusLine = $"Memory pressure handled: {level}";
        StateHasChanged();
    }
}
