using Ravia.Bridge;

namespace Ravia.Samples.M2b;

/// <summary>
/// Interactive <c>M2b</c> showcase demonstrating <c>Ravia.Bridge</c> macOS Cocoa adapters
/// and on-demand VoiceOver accessibility (<c>NSAccessibility</c>).
/// </summary>
public partial class App
{
    private const string KeychainService = "dev.ravia-ui.samples.m2b";
    private const string KeychainAccount = "demo-secret";

    private bool _showBrandImage;
    private bool _trayVisible;
    private string _secretInput = string.Empty;
    private string _statusMessage = "Ready. Press T to toggle theme, Cmd+O/Cmd+S/Cmd+N for native menu shortcuts, or inspect with VoiceOver.";

    /// <summary>Creates the <c>M2b</c> showcase component.</summary>
    public App(bool smokeCheckMode = false)
    {
        // Keep the 16 MiB lazy GPU image shelf atlas unallocated during --smoke-check so M2b proves
        // real MacOsBridge + NSAccessibility idle overhead stays strictly < 35 MiB with 1 draw call.
        _showBrandImage = !smokeCheckMode;
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Bridge.MenuBar.SetMenus([
            new MenuSection("File", [
                MenuItem.Action("file.open", "Open...", HandleOpenFile, new MenuKeyEquivalent("o")),
                MenuItem.Action("file.save", "Save As...", HandleSaveFile, new MenuKeyEquivalent("s")),
                MenuItem.Separator(),
                MenuItem.Action("file.notify", "Test Notification", HandleSendNotification, new MenuKeyEquivalent("n")),
            ]),
            new MenuSection("Tools", [
                MenuItem.Action("tools.copy", "Copy Status", HandleCopyStatus, new MenuKeyEquivalent("c", MenuModifiers.Command | MenuModifiers.Shift)),
                MenuItem.Action("tools.tray", "Toggle Tray Icon", ToggleTrayIcon, new MenuKeyEquivalent("t", MenuModifiers.Command | MenuModifiers.Shift)),
            ]),
        ]);
    }

    /// <inheritdoc />
    protected override void OnUnhandledAsyncException(Exception exception)
    {
        _statusMessage = $"Bridge error: {exception.Message}";
        StateHasChanged();
    }

    private void ToggleBrandImage()
    {
        _showBrandImage = !_showBrandImage;
        _statusMessage = _showBrandImage ? "Brand image shown (Alt='Ravia UI Brand Mark')." : "Brand image hidden.";
        StateHasChanged();
    }

    private void ToggleTrayIcon()
    {
        _trayVisible = !_trayVisible;
        if (_trayVisible)
        {
            Bridge.TrayIcon.SetState(new TrayIconState(
                Title: "Ravia",
                Tooltip: "Ravia UI M2b Showcase",
                IsVisible: true));
            Bridge.TrayIcon.SetMenu([
                MenuItem.Action("tray.notify", "Ping Status", () =>
                {
                    _statusMessage = "Activated from macOS menu bar tray icon!";
                    StateHasChanged();
                }),
                MenuItem.Separator(),
                MenuItem.Action("tray.hide", "Hide Tray Icon", ToggleTrayIcon),
            ]);
            _statusMessage = "macOS menu bar tray icon shown.";
        }
        else
        {
            Bridge.TrayIcon.Hide();
            _statusMessage = "macOS menu bar tray icon hidden.";
        }

        StateHasChanged();
    }

    private void HandleSecretInput(in UiEvent e)
    {
        _secretInput = GetInputText(in e);
        StateHasChanged();
    }

    private void HandleSaveSecret() => RunAsync(async () =>
    {
        SecureStoreStatus status = await Bridge.SecureStore.SetAsync(KeychainService, KeychainAccount, _secretInput);
        _statusMessage = $"Keychain SetAsync -> {status}";
        StateHasChanged();
    });

    private void HandleLoadSecret() => RunAsync(async () =>
    {
        SecureStoreResult result = await Bridge.SecureStore.GetAsync(KeychainService, KeychainAccount);
        if (result.IsSuccess)
        {
            _secretInput = result.Value ?? string.Empty;
            _statusMessage = $"Keychain GetAsync -> Ok ({_secretInput.Length} chars loaded).";
        }
        else
        {
            _statusMessage = $"Keychain GetAsync -> {result.Status} {result.ErrorMessage}";
        }

        StateHasChanged();
    });

    private void HandleRemoveSecret() => RunAsync(async () =>
    {
        SecureStoreStatus status = await Bridge.SecureStore.RemoveAsync(KeychainService, KeychainAccount);
        _statusMessage = $"Keychain RemoveAsync -> {status}";
        StateHasChanged();
    });

    private void HandleOpenFile() => RunAsync(async () =>
    {
        FileDialogResult result = await Bridge.FileDialog.OpenAsync(new OpenFileDialogOptions(
            Title: "Choose a Document or Image",
            Filters: [new FileFilter("Documents & Images", ["txt", "md", "png", "jpg"])]));
        _statusMessage = result.IsCancelled ? "Open dialog cancelled." : $"Opened: {result.FirstPath}";
        StateHasChanged();
    });

    private void HandleSaveFile() => RunAsync(async () =>
    {
        FileDialogResult result = await Bridge.FileDialog.SaveAsync(new SaveFileDialogOptions(
            Title: "Save Ravia Report",
            DefaultFileName: "ravia-bridge-report.txt",
            Filters: [new FileFilter("Text", ["txt"])]));
        _statusMessage = result.IsCancelled ? "Save dialog cancelled." : $"Selected save path: {result.FirstPath}";
        StateHasChanged();
    });

    private void HandleCopyStatus()
    {
        Bridge.Clipboard.SetText(_statusMessage);
        _statusMessage = "Copied current status to macOS NSPasteboard.";
        StateHasChanged();
    }

    private void HandlePasteClipboard()
    {
        string? text = Bridge.Clipboard.GetText();
        _statusMessage = string.IsNullOrEmpty(text) ? "Clipboard is empty." : $"Clipboard: {text}";
        StateHasChanged();
    }

    private void HandleShareStatus() => RunAsync(async () =>
    {
        ShareResult result = await Bridge.Share.ShareAsync(new ShareRequest(
            Text: _statusMessage,
            Anchor: new ShareAnchorRect(420f, 180f, 120f, 40f)));
        _statusMessage = $"ShareAsync -> {result.Status} {result.ErrorMessage}";
        StateHasChanged();
    });

    private void HandleSendNotification() => RunAsync(async () =>
    {
        NotificationPermissionStatus perm = await Bridge.Notifications.RequestPermissionAsync();
        NotificationResult result = await Bridge.Notifications.ShowAsync(new NotificationRequest(
            Id: "ravia-m2b-ping",
            Title: "Ravia UI",
            Body: "Hello from Ravia.Bridge on macOS!"));
        _statusMessage = $"Notifications -> permission={perm}, show={result.Status}";
        StateHasChanged();
    });
}
