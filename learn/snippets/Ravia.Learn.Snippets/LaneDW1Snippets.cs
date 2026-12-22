using Ravia.Bridge;
using Ravia.Host;
using Ravia.RichText;

namespace Ravia.Learn.Snippets;

#region MobileImeAndLocalNotifications
public sealed class MobileNotesAndNotificationExample : RaviaComponent
{
    private readonly RichDocument _richNotes = RichDocument.FromMarkdown(
        "**Release Notes**\n- Pooled `UITextView` / multiline `EditText` for `<TextArea>`\n- Soft-keyboard IME proxy for `<RichTextEditor>`");
    private string _summary = string.Empty;
    private string _status = "Ready";
    private RichTextEditor? _editor;

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style root = Style.Default with
        {
            Direction = FlexDirection.Column,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(16f),
            GapRow = 12f,
        };
        _ = b.OpenCol(in root, selfId.Value);

        _ = b.TextArea(
            Style.Default with
            {
                Width = Dimension.Percent(100f),
                Padding = Edges.All(8f),
                BorderWidth = 1f,
            },
            value: _summary,
            hasControlledValue: true,
            placeholderUtf8: "Multi-line summary..."u8,
            rows: 3,
            componentId: selfId.Value,
            stableKey: 10u,
            eventSlotId: 1);

        if (!b.TryGetChild(selfId, 20u, 0u, out RichTextEditor? editor, out ComponentId editorId))
        {
            editor = new RichTextEditor
            {
                Document = _richNotes,
                Placeholder = "Tap on iOS or Android to edit with the software keyboard...",
            };
            editorId = b.MountChild(selfId, 20u, 0u, editor);
        }

        _editor = editor;
        b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);

        Style statusStyle = Style.Default with { FontSize = 13f };
        _ = b.Text(in statusStyle, $"{_status}");
        b.CloseCol();
    }

    public void SendReleaseReminder() => RunAsync(async () =>
    {
        _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
        NotificationPermissionStatus permission = await Bridge.Notifications.RequestPermissionAsync();
        if (permission != NotificationPermissionStatus.Granted)
        {
            _status = $"Permission: {permission}";
            StateHasChanged();
            return;
        }

        NotificationResult result = await Bridge.Notifications.ShowAsync(new NotificationRequest(
            Id: "release-notes-1",
            Title: "Release Notes Saved",
            Body: string.IsNullOrWhiteSpace(_summary) ? _richNotes.ToPlainText() : _summary,
            Subtitle: "Ravia Mobile Bridge"));
        _status = $"Notification: {result.Status} (blocks: {_editor?.EffectiveDocument.BlockCount ?? 0})";
        StateHasChanged();
    });
}
#endregion

#region MacOsHapticsWindowSetup
public static class MacOsHapticsWindowSetupExample
{
    public static WindowOptions CreateWithTrackpadHaptics(bool smokeCheck = false) =>
        new(
            Title: "Ravia UI — Trackpad Haptics & Local Notifications",
            LogicalWidth: 430f,
            LogicalHeight: 844f,
            SmokeCheckMode: smokeCheck,
            BridgeFactory: smokeCheck ? null : MacOsBridge.CreateDefault);
}
#endregion
