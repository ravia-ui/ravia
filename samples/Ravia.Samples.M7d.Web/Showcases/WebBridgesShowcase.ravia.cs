using Ravia.Bridge;
using Ravia.Web.Bridges;

namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>
/// Self-contained portable showcase exercising Lane D Wave 5A browser bridges
/// (<see cref="IWebAuthenticator"/>, <see cref="IFileDialog"/>, <see cref="IBrowserFileHandleStore"/>,
/// <see cref="IPreferences"/>, <see cref="ISecureStore"/>, <see cref="IRestorationState"/>,
/// <see cref="IGeolocation"/>, <see cref="IWakelock"/>, <see cref="INotifications"/>,
/// <see cref="IConnectivity"/>, and <see cref="IAppDirectories"/>) at 0 B steady-state GC.
/// </summary>
public partial class WebBridgesShowcase : IDisposable
{
    private const string RestorationBucket = "bridges.showcase";
    private const string DraftKey = "draft";

    private IDisposable? _restorationHandle;
    private IDisposable? _wakelockScope;
    private string _draft = string.Empty;
    private string _status = "Ready";
    private string _connectivityLabel = "Online";
    private string _wakelockLabel = "Keep Screen On";
    private string _appDataPath = "/opfs/app-data";

    /// <summary>Current user draft persisted via <see cref="IRestorationState"/>.</summary>
    public string Draft => _draft;

    /// <summary>Current human-readable bridge status line.</summary>
    public string Status => _status;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        if (Preferences is { IsSupported: true })
        {
            _status = Preferences.GetString("last_status", "Ready", "bridges") ?? "Ready";
        }

        if (AppDirectories is { IsSupported: true })
        {
            _appDataPath = AppDirectories.AppDataDirectory;
        }

        if (Connectivity is { IsSupported: true })
        {
            _connectivityLabel = Connectivity.CurrentState.HasInternet ? "Online" : "Offline";
        }

        if (Restoration is { IsSupported: true })
        {
            if (Restoration.TryConsumeBucket(RestorationBucket, out IRestorationReader? reader) &&
                reader.TryGetString(DraftKey, out string? savedDraft))
            {
                _draft = savedDraft;
            }

            _restorationHandle = Restoration.RegisterParticipant(RestorationBucket, SaveDraftState);
        }
    }

    private void SaveDraftState(IRestorationWriter writer)
    {
        _ = writer.TrySetString(DraftKey, _draft);
    }

    private void OnSignInClick() => _ = SignInAsync();

    private void OnPickFileClick() => _ = PickFileAsync();

    private void OnLocateClick() => _ = LocateAsync();

    private void OnNotifyClick() => _ = NotifyAsync();

    /// <summary>Executes the OIDC PKCE sign-in flow and stores the callback code via <see cref="ISecureStore"/>.</summary>
    public async Task SignInAsync()
    {
        if (Auth is null || !Auth.IsSupported)
        {
            SetStatus("WebAuthenticator unavailable");
            return;
        }

        var options = new WebAuthenticatorOptions(
            new Uri("https://idp.example/authorize?client_id=ravia&state=demo-state"),
            new Uri("https://app.ravia.example/auth/callback"));
        WebAuthenticatorResult result = await Auth.AuthenticateAsync(options).ConfigureAwait(false);
        if (result.Status == WebAuthenticatorStatus.Success &&
            result.TryGetQueryParameter("code", out string? code))
        {
            if (SecureStore is { IsSupported: true })
            {
                _ = await SecureStore.SetAsync("ravia.auth", "last_code", code).ConfigureAwait(false);
            }

            SetStatus("Signed in");
        }
        else
        {
            SetStatus(result.ErrorMessage ?? "Sign-in cancelled");
        }
    }

    /// <summary>Opens a file picker dialog and reads selected bytes through <see cref="IBrowserFileHandleStore"/>.</summary>
    public async Task PickFileAsync()
    {
        if (FileDialog is null || !FileDialog.IsSupported)
        {
            SetStatus("FileDialog unavailable");
            return;
        }

        FileDialogResult res = await FileDialog.OpenAsync(new OpenFileDialogOptions(
            Filters: [new FileFilter("Text", ["txt", "md"])])).ConfigureAwait(false);
        if (res.IsCancelled || res.FirstPath is null)
        {
            SetStatus("File picker cancelled");
            return;
        }

        if (FileHandles is not null)
        {
            byte[]? bytes = await FileHandles.ReadBytesAsync(res.FirstPath).ConfigureAwait(false);
            SetStatus(bytes is not null ? "File loaded" : "File selected");
        }
        else
        {
            SetStatus("File selected");
        }
    }

    /// <summary>Queries a single-shot geolocation fix via <see cref="IGeolocation"/>.</summary>
    public async Task LocateAsync()
    {
        if (Geolocation is null || !Geolocation.IsSupported)
        {
            SetStatus("Geolocation unavailable");
            return;
        }

        GeolocationResult fix = await Geolocation.GetLocationAsync().ConfigureAwait(false);
        SetStatus(fix.IsOk ? "Location acquired" : "Location unavailable");
    }

    private void ToggleWakelock()
    {
        if (Wakelock is null || !Wakelock.IsSupported)
        {
            SetStatus("Wakelock unavailable");
            return;
        }

        if (_wakelockScope is not null)
        {
            _wakelockScope.Dispose();
            _wakelockScope = null;
            _wakelockLabel = "Keep Screen On";
            SetStatus("Wakelock released");
        }
        else
        {
            _wakelockScope = Wakelock.AcquireScope();
            _wakelockLabel = "Release Wakelock";
            SetStatus("Wakelock active");
        }
    }

    /// <summary>Requests notification permission and displays a local browser notification.</summary>
    public async Task NotifyAsync()
    {
        if (Notifications is null || !Notifications.IsSupported)
        {
            SetStatus("Notifications unavailable");
            return;
        }

        NotificationPermissionStatus perm = await Notifications.RequestPermissionAsync().ConfigureAwait(false);
        if (perm != NotificationPermissionStatus.Granted)
        {
            SetStatus("Notification permission denied");
            return;
        }

        NotificationResult shown = await Notifications.ShowAsync(
            new NotificationRequest("ravia-demo", "Ravia Web", "Local browser notification active")).ConfigureAwait(false);
        SetStatus(shown.Status == NotificationStatus.Delivered ? "Notification delivered" : "Notification failed");
    }

    private void SetStatus(string status)
    {
        _status = status;
        if (Preferences is { IsSupported: true })
        {
            Preferences.SetString("last_status", status, "bridges");
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _restorationHandle?.Dispose();
        _restorationHandle = null;
        _wakelockScope?.Dispose();
        _wakelockScope = null;
    }
}
