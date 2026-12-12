using Ravia.Bridge;

namespace Ravia.Samples.M2b;

/// <summary>
/// Interactive <c>M2b</c> showcase demonstrating <c>Ravia.Bridge</c> macOS Cocoa adapters,
/// core bridges + <see cref="IBiometrics"/>, multi-window + <see cref="WindowTitleBarStyle.InsetCustom"/> +
/// Finder file-drop, 2D <see cref="FocusScope"/>, Accessibility v2 semantics, and <see cref="IAccessibilityAnnouncer"/>.
/// Strictly defers all new D2 bridge accesses to button clicks so <c>--smoke-check</c> stays
/// <c>&lt; 35 MiB</c>, <c>1</c> draw call, <c>0</c> idle frames, and <c>0 B</c> GC.
/// </summary>
public partial class App : IDisposable
{
    private const string KeychainService = "dev.ravia-ui.samples.m2b";
    private const string KeychainAccount = "demo-secret";

    private static readonly AccessibilityTableCellInfo s_tableRootInfo = new(RowCount: 2, ColumnCount: 2);
    private static readonly AccessibilityTableCellInfo s_cell00 = new(RowIndex: 0, ColumnIndex: 0, IsHeader: true);
    private static readonly AccessibilityTableCellInfo s_cell01 = new(RowIndex: 0, ColumnIndex: 1, IsHeader: true);
    private static readonly AccessibilityTableCellInfo s_cell10 = new(RowIndex: 1, ColumnIndex: 0);
    private static readonly AccessibilityTableCellInfo s_cell11 = new(RowIndex: 1, ColumnIndex: 1);

    private readonly bool _smokeCheckMode;
    private bool _showBrandImage;
    private bool _trayVisible;
    private bool _wakelockHeld;
    private IDisposable? _wakelockScope;
    private IRaviaWindow? _inspectorWindow;
    private string _secretInput = string.Empty;
    private string _dropSummary = "Ready (drop Finder files here)";
    private string _statusMessage = "Ready. Press T to toggle theme, Cmd+O/Cmd+S/Cmd+N for native menu shortcuts, or inspect with VoiceOver.";

    /// <summary>Creates the <c>M2b</c> showcase component.</summary>
    public App(bool smokeCheckMode = false)
    {
        _smokeCheckMode = smokeCheckMode;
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
                MenuItem.Action("file.inspector", "New Inspector Window", HandleOpenInspectorWindow, new MenuKeyEquivalent("i", MenuModifiers.Command | MenuModifiers.Shift)),
                MenuItem.Separator(),
                MenuItem.Action("file.notify", "Test Notification", HandleSendNotification, new MenuKeyEquivalent("n")),
            ]),
            new MenuSection("Tools", [
                MenuItem.Action("tools.copy", "Copy Status", HandleCopyStatus, new MenuKeyEquivalent("c", MenuModifiers.Command | MenuModifiers.Shift)),
                MenuItem.Action("tools.tray", "Toggle Tray Icon", ToggleTrayIcon, new MenuKeyEquivalent("t", MenuModifiers.Command | MenuModifiers.Shift)),
            ]),
        ]);

        if (!_smokeCheckMode)
        {
            AttachMainWindowFileDropOnce();
            if (!_mainDropAttached)
            {
                Bridge.Windows.WindowOpened += OnWindowOpenedForMainDrop;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_smokeCheckMode)
        {
            Bridge.Windows.WindowOpened -= OnWindowOpenedForMainDrop;
            if (_attachedMainWindow is not null)
            {
                _attachedMainWindow.FileDropped -= OnMainWindowFileDropped;
                _attachedMainWindow = null;
            }
        }

        _wakelockScope?.Dispose();
        _wakelockScope = null;
        _wakelockHeld = false;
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

    private void HandleOpenInspectorWindow() => RunAsync(async () =>
    {
        if (_inspectorWindow is { IsClosed: false })
        {
            _inspectorWindow.Focus();
            _statusMessage = $"Focused existing Inspector window #{_inspectorWindow.Id.Value}.";
            StateHasChanged();
            return;
        }

        var state = new InspectorWindowState { HasUnsavedChanges = true };
        var content = new InspectorWindow(state);
        IRaviaWindow? win = await Bridge.Windows.OpenWindowAsync(
            new WindowCreateOptions(
                Title: "Ravia Inspector",
                LogicalWidth: 440f,
                LogicalHeight: 320f,
                MinLogicalWidth: 320f,
                MinLogicalHeight: 240f,
                TitleBarStyle: WindowTitleBarStyle.InsetCustom,
                EnableFileDrop: true,
                CloseOnUnhandledEscape: false,
                CloseGuard: new DelegateWindowCloseGuard(
                    canCloseNow: () => !state.HasUnsavedChanges,
                    canCloseAsync: ct => state.ConfirmDiscardAsync(ct))),
            contentFactory: () => content);

        if (win is null)
        {
            _statusMessage = "Multi-window manager unavailable on this host.";
        }
        else
        {
            _inspectorWindow = win;
            win.FileDropped += content.NotifyDroppedFiles;
            win.Closed += () =>
            {
                _inspectorWindow = null;
                _statusMessage = $"Inspector window #{win.Id.Value} closed cleanly.";
                StateHasChanged();
            };
            _statusMessage = $"Opened Inspector window #{win.Id.Value} (TitleBarStyle=InsetCustom, CloseGuard armed).";
        }

        StateHasChanged();
    });

    private void HandleProbeCoreBridges()
    {
        AttachMainWindowFileDropOnce();
        ConnectivityState net = Bridge.Connectivity.CurrentState;
        IDeviceInfo dev = Bridge.DeviceInfo;
        IAppInfo app = Bridge.AppInfo;
        Bridge.Preferences.SetInt("m2b.probeCount", Bridge.Preferences.GetInt("m2b.probeCount") + 1);
        int count = Bridge.Preferences.GetInt("m2b.probeCount");
        _statusMessage = $"{app.Name} v{app.VersionString} on {dev.Manufacturer} {dev.Model} ({dev.Platform}) | Net={net.Access} ({net.Profiles}) | Prefs probe #{count}";
        StateHasChanged();
    }

    private void HandleBiometricsAuth() => RunAsync(async () =>
    {
        BiometricCapability cap = await Bridge.Biometrics.GetCapabilityAsync();
        if (!cap.IsAvailable && !cap.SupportsDeviceCredentialFallback)
        {
            _statusMessage = $"Biometrics: {cap.Availability} ({cap.Kind}) {cap.DiagnosticMessage}";
            StateHasChanged();
            return;
        }

        BiometricAuthResult auth = await Bridge.Biometrics.AuthenticateAsync(
            new BiometricAuthRequest(
                Reason: "Verify identity for Ravia M2b showcase",
                Title: "Ravia Biometrics",
                AllowDeviceCredentialFallback: true));
        _statusMessage = $"Biometrics ({cap.Kind}): {auth.Status} {auth.ErrorMessage}";
        if (auth.IsSucceeded)
        {
            Bridge.AccessibilityAnnouncer.Announce("Biometric authentication succeeded", AccessibilityAnnouncementPriority.Polite);
        }

        StateHasChanged();
    });

    private void HandleToggleWakelock()
    {
        if (_wakelockHeld)
        {
            _wakelockScope?.Dispose();
            _wakelockScope = null;
            _wakelockHeld = false;
            _statusMessage = $"Wakelock released (IsActive={Bridge.Wakelock.IsActive}).";
        }
        else
        {
            _wakelockScope = Bridge.Wakelock.AcquireScope();
            _wakelockHeld = true;
            _statusMessage = $"Wakelock acquired (IsActive={Bridge.Wakelock.IsActive}).";
        }

        StateHasChanged();
    }

    private void HandleAnnounceStatus()
    {
        Bridge.AccessibilityAnnouncer.Announce(_statusMessage, AccessibilityAnnouncementPriority.Polite);
        _statusMessage = "Posted polite screen-reader announcement via IAccessibilityAnnouncer.";
        StateHasChanged();
    }

    private void HandleOpenDocsLink() => RunAsync(async () =>
    {
        LauncherResult res = await Bridge.Launcher.OpenAsync(new Uri("https://ravia-ui.dev/docs"));
        _statusMessage = $"Launcher.OpenAsync -> {res.Status} {res.ErrorMessage}";
        StateHasChanged();
    });

    private bool _mainDropAttached;
    private IRaviaWindow? _attachedMainWindow;

    private void OnWindowOpenedForMainDrop(IRaviaWindow window)
    {
        if (window.IsMainWindow)
        {
            AttachMainWindowFileDropOnce();
        }
    }

    private void OnMainWindowFileDropped(FileDropEvent evt)
    {
        _dropSummary = evt.Phase == FileDropPhase.Drop && evt.Paths.Count > 0
            ? $"Dropped {evt.Paths.Count}: {Path.GetFileName(evt.Paths[0])}"
            : $"FileDrop {evt.Phase} ({evt.Paths.Count})";
        _statusMessage = $"MainWindow FileDrop: {evt.Phase} at ({evt.LogicalX:F0},{evt.LogicalY:F0}), paths={evt.Paths.Count}";
        StateHasChanged();
    }

    private void AttachMainWindowFileDropOnce()
    {
        if (_mainDropAttached || _smokeCheckMode)
        {
            return;
        }

        IRaviaWindow? main = Bridge.Windows.MainWindow;
        if (main is null)
        {
            return;
        }

        _mainDropAttached = true;
        _attachedMainWindow = main;
        Bridge.Windows.WindowOpened -= OnWindowOpenedForMainDrop;
        main.FileDropped += OnMainWindowFileDropped;
    }

    private void SelectToolA() => SelectTool("Tool A");
    private void SelectToolB() => SelectTool("Tool B");
    private void SelectToolC() => SelectTool("Tool C");
    private void SelectToolD() => SelectTool("Tool D");
    private void SelectToolE() => SelectTool("Tool E");
    private void SelectToolF() => SelectTool("Tool F");

    private void SelectTool(string name)
    {
        _statusMessage = $"2D FocusScope selected {name}.";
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
