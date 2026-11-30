using Ravia.Bridge;

namespace Ravia.Samples.M2c.Shared;

/// <summary>Shared cross-platform M2c mobile &amp; safe-area showcase component.</summary>
public partial class App
{
    private readonly List<ChatMessage> _messages = CreateInitialFeed();
    private string _draftMessage = string.Empty;
    private string _statusLine = "Active — 0 native overlays allocated while unfocused.";
    private int _sentCount;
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

    private void TriggerSelectionHaptic()
    {
        bool fired = Bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
        _statusLine = fired ? "Haptic triggered: Selection" : "Haptics unavailable on this host (desktop fallback).";
        StateHasChanged();
    }

    private void TriggerSuccessHaptic()
    {
        bool fired = Bridge.Haptics.Trigger(HapticFeedbackKind.Success);
        _statusLine = fired ? "Haptic triggered: Success" : "Haptics unavailable on this host (desktop fallback).";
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
