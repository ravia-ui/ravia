namespace Ravia.Bridge;

/// <summary>Deterministic in-memory <see cref="IFileDialog"/> test double.</summary>
public sealed class InMemoryFileDialog : IFileDialog
{
    private readonly Queue<FileDialogResult> _openResults = new();
    private readonly Queue<FileDialogResult> _saveResults = new();

    /// <summary>Last options passed to <see cref="OpenAsync"/>.</summary>
    public OpenFileDialogOptions? LastOpenOptions { get; private set; }

    /// <summary>Last options passed to <see cref="SaveAsync"/>.</summary>
    public SaveFileDialogOptions? LastSaveOptions { get; private set; }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <summary>Controls whether <see cref="SaveAsync"/> is reported as supported (defaults to <c>true</c>).</summary>
    public bool CanSave { get; set; } = true;

    /// <summary>Enqueues the next result returned by <see cref="OpenAsync"/>.</summary>
    public void EnqueueOpenResult(FileDialogResult result) => _openResults.Enqueue(result);

    /// <summary>Enqueues the next result returned by <see cref="SaveAsync"/>.</summary>
    public void EnqueueSaveResult(FileDialogResult result) => _saveResults.Enqueue(result);

    /// <inheritdoc />
    public ValueTask<FileDialogResult> OpenAsync(
        OpenFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        LastOpenOptions = options;
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(FileDialogResult.Cancelled);
        }

        return ValueTask.FromResult(_openResults.Count > 0 ? _openResults.Dequeue() : FileDialogResult.Cancelled);
    }

    /// <inheritdoc />
    public ValueTask<FileDialogResult> SaveAsync(
        SaveFileDialogOptions options = default,
        CancellationToken cancellationToken = default)
    {
        LastSaveOptions = options;
        if (!CanSave || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(FileDialogResult.Cancelled);
        }

        return ValueTask.FromResult(_saveResults.Count > 0 ? _saveResults.Dequeue() : FileDialogResult.Cancelled);
    }
}

/// <summary>Deterministic in-memory <see cref="ISecureStore"/> test double.</summary>
public sealed class InMemorySecureStore : ISecureStore
{
    private readonly Dictionary<(string Service, string Account), string> _items = new();
    private readonly Lock _lock = new();

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <summary>Number of stored secrets.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _items.Count;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<SecureStoreResult> GetAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new SecureStoreResult(SecureStoreStatus.AccessDenied, ErrorMessage: "Cancelled."));
        }

        lock (_lock)
        {
            return ValueTask.FromResult(_items.TryGetValue((service, account), out string? value)
                ? SecureStoreResult.Found(value)
                : SecureStoreResult.Missing);
        }
    }

    /// <inheritdoc />
    public ValueTask<SecureStoreStatus> SetAsync(
        string service,
        string account,
        string secret,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentNullException.ThrowIfNull(secret);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(SecureStoreStatus.AccessDenied);
        }

        lock (_lock)
        {
            _items[(service, account)] = secret;
            return ValueTask.FromResult(SecureStoreStatus.Ok);
        }
    }

    /// <inheritdoc />
    public ValueTask<SecureStoreStatus> RemoveAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(SecureStoreStatus.AccessDenied);
        }

        lock (_lock)
        {
            return ValueTask.FromResult(_items.Remove((service, account))
                ? SecureStoreStatus.Ok
                : SecureStoreStatus.NotFound);
        }
    }
}

/// <summary>Deterministic in-memory <see cref="IShare"/> test double.</summary>
public sealed class InMemoryShare : IShare
{
    private readonly List<ShareRequest> _history = new();
    private readonly List<string> _revealedFilePaths = new();

    /// <summary>All share requests submitted so far.</summary>
    public IReadOnlyList<ShareRequest> History => _history;

    /// <summary>All file paths passed to <see cref="RevealInFileManagerAsync"/>.</summary>
    public IReadOnlyList<string> RevealedFilePaths => _revealedFilePaths;

    /// <summary>Status returned for valid non-cancelled share requests (defaults to <see cref="ShareStatus.Presented"/>).</summary>
    public ShareStatus NextStatus { get; set; } = ShareStatus.Presented;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool CanRevealInFileManager => true;

    /// <inheritdoc />
    public ValueTask<ShareResult> ShareAsync(
        ShareRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new ShareResult(ShareStatus.Cancelled));
        }

        if (!request.HasContent)
        {
            return ValueTask.FromResult(new ShareResult(ShareStatus.InvalidRequest, "Share request contains no text, URL, or file paths."));
        }

        _history.Add(request);
        return ValueTask.FromResult(new ShareResult(NextStatus));
    }

    /// <inheritdoc />
    public ValueTask<bool> RevealInFileManagerAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || string.IsNullOrWhiteSpace(filePath))
        {
            return ValueTask.FromResult(false);
        }

        _revealedFilePaths.Add(filePath);
        return ValueTask.FromResult(true);
    }
}

/// <summary>Deterministic in-memory <see cref="INotifications"/> test double.</summary>
public sealed class InMemoryNotifications : INotifications
{
    private readonly List<NotificationRequest> _delivered = new();

    /// <summary>Permission status returned by <see cref="RequestPermissionAsync"/>.</summary>
    public NotificationPermissionStatus PermissionStatus { get; set; } = NotificationPermissionStatus.Granted;

    /// <summary>Currently active delivered notifications.</summary>
    public IReadOnlyList<NotificationRequest> Delivered => _delivered;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(cancellationToken.IsCancellationRequested ? NotificationPermissionStatus.Denied : PermissionStatus);

    /// <inheritdoc />
    public ValueTask<NotificationResult> ShowAsync(
        NotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.Error, "Cancelled."));
        }

        if (string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Title))
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.InvalidRequest, "Notification Id and Title are required."));
        }

        if (PermissionStatus == NotificationPermissionStatus.RequiresAppBundle)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.RequiresAppBundle, "App bundle required."));
        }

        if (PermissionStatus == NotificationPermissionStatus.Denied)
        {
            return ValueTask.FromResult(new NotificationResult(NotificationStatus.PermissionDenied, "Permission denied."));
        }

        _delivered.RemoveAll(n => string.Equals(n.Id, request.Id, StringComparison.Ordinal));
        _delivered.Add(request);
        return ValueTask.FromResult(new NotificationResult(NotificationStatus.Delivered));
    }

    /// <inheritdoc />
    public ValueTask<bool> CancelAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id) || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        return ValueTask.FromResult(_delivered.RemoveAll(n => string.Equals(n.Id, id, StringComparison.Ordinal)) > 0);
    }
}

/// <summary>Deterministic in-memory <see cref="IMenuBar"/> test double.</summary>
public sealed class InMemoryMenuBar : IMenuBar
{
    private IReadOnlyList<MenuSection> _sections = Array.Empty<MenuSection>();

    /// <summary>Current top-level menu bar sections.</summary>
    public IReadOnlyList<MenuSection> Sections => _sections;

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public event Action<string>? ItemInvoked;

    /// <inheritdoc />
    public void SetMenus(IReadOnlyList<MenuSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        _sections = sections;
    }

    /// <inheritdoc />
    public void Clear() => _sections = Array.Empty<MenuSection>();

    /// <summary>Simulates user activation of a menu item by <paramref name="itemId"/>.</summary>
    public bool InvokeItem(string itemId)
    {
        MenuItem? found = FindById(_sections, itemId);
        if (found is null || !found.IsEnabled)
        {
            return false;
        }

        found.OnClick?.Invoke();
        ItemInvoked?.Invoke(found.Id);
        return true;
    }

    internal static MenuItem? FindById(IReadOnlyList<MenuSection> sections, string itemId)
    {
        for (int i = 0; i < sections.Count; i++)
        {
            MenuItem? hit = FindInItems(sections[i].Items, itemId);
            if (hit is not null)
            {
                return hit;
            }
        }

        return null;
    }

    internal static MenuItem? FindInItems(IReadOnlyList<MenuItem> items, string itemId)
    {
        for (int i = 0; i < items.Count; i++)
        {
            MenuItem item = items[i];
            if (item.Kind == MenuItemKind.Action && string.Equals(item.Id, itemId, StringComparison.Ordinal))
            {
                return item;
            }

            if (item.Kind == MenuItemKind.Submenu)
            {
                MenuItem? nested = FindInItems(item.Children, itemId);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }
}

/// <summary>Deterministic in-memory <see cref="ITrayIcon"/> test double.</summary>
public sealed class InMemoryTrayIcon : ITrayIcon
{
    private IReadOnlyList<MenuItem>? _menuItems;

    /// <summary>Last visual state configured via <see cref="SetState"/>.</summary>
    public TrayIconState State { get; private set; }

    /// <summary>Current attached tray menu items, or <c>null</c>.</summary>
    public IReadOnlyList<MenuItem>? MenuItems => _menuItems;

    /// <summary>True once <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed { get; private set; }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool IsVisible => !IsDisposed && State.IsVisible;

    /// <inheritdoc />
    public event Action? Clicked;

    /// <inheritdoc />
    public event Action<string>? MenuItemInvoked;

    /// <inheritdoc />
    public void SetState(in TrayIconState state)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        State = state;
    }

    /// <inheritdoc />
    public void SetMenu(IReadOnlyList<MenuItem>? items)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        _menuItems = items;
    }

    /// <inheritdoc />
    public void Hide()
    {
        State = State with { IsVisible = false };
    }

    /// <summary>Simulates clicking the tray icon (fires <see cref="Clicked"/> only when no menu is attached).</summary>
    public void SimulateClick()
    {
        if (IsVisible && (_menuItems is null || _menuItems.Count == 0))
        {
            Clicked?.Invoke();
        }
    }

    /// <summary>Simulates activating a tray menu item by <paramref name="itemId"/>.</summary>
    public bool SimulateMenuItem(string itemId)
    {
        if (_menuItems is null)
        {
            return false;
        }

        MenuItem? found = InMemoryMenuBar.FindInItems(_menuItems, itemId);
        if (found is null || !found.IsEnabled)
        {
            return false;
        }

        found.OnClick?.Invoke();
        MenuItemInvoked?.Invoke(found.Id);
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IsDisposed = true;
        State = State with { IsVisible = false };
        _menuItems = null;
    }
}

/// <summary>Deterministic, zero-GC in-memory <see cref="IHaptics"/> test double.</summary>
public sealed class InMemoryHaptics : IHaptics
{
    private readonly HapticFeedbackKind[] _ring = new HapticFeedbackKind[64];
    private int _count;

    /// <summary>When <c>false</c>, <see cref="Trigger"/> simulates an unsupported device and returns <c>false</c>.</summary>
    public bool IsSupported { get; set; } = true;

    /// <summary>Total number of haptics triggered since creation or <see cref="Reset"/>.</summary>
    public int TriggerCount => _count;

    /// <summary>Most recently triggered <see cref="HapticFeedbackKind"/>, or <c>null</c> if none.</summary>
    public HapticFeedbackKind? LastTriggered { get; private set; }

    /// <inheritdoc />
    public bool Trigger(HapticFeedbackKind kind)
    {
        if (!IsSupported)
        {
            return false;
        }

        _ring[_count & (_ring.Length - 1)] = kind;
        _count++;
        LastTriggered = kind;
        return true;
    }

    /// <summary>Copies up to the last 64 triggered haptic kinds into <paramref name="destination"/> (0 B GC).</summary>
    public int CopyRecent(Span<HapticFeedbackKind> destination)
    {
        int available = Math.Min(_count, _ring.Length);
        int toCopy = Math.Min(available, destination.Length);
        int start = _count - toCopy;
        for (int i = 0; i < toCopy; i++)
        {
            destination[i] = _ring[(start + i) & (_ring.Length - 1)];
        }

        return toCopy;
    }

    /// <summary>Resets recorded trigger history.</summary>
    public void Reset()
    {
        _count = 0;
        LastTriggered = null;
    }
}

/// <summary>
/// Convenience aggregate exposing strongly typed in-memory implementations of all thirteen
/// <see cref="IRaviaBridge"/> capabilities backed by an O(1) generic-slot
/// <see cref="RaviaBridgeServices"/> registry for deterministic unit and integration testing.
/// </summary>
public sealed partial class InMemoryRaviaBridge : IRaviaBridge, IServiceProvider, IRaviaBridgeOverrideProvider, IDisposable
{
    private readonly RaviaBridgeServices _services;

    /// <summary>Creates a fresh <see cref="InMemoryRaviaBridge"/> with all 13 in-memory doubles.</summary>
    public InMemoryRaviaBridge()
    {
        Clipboard = new InMemoryClipboard();
        FileDialog = new InMemoryFileDialog();
        SecureStore = new InMemorySecureStore();
        Share = new InMemoryShare();
        Notifications = new InMemoryNotifications();
        MenuBar = new InMemoryMenuBar();
        TrayIcon = new InMemoryTrayIcon();
        Haptics = new InMemoryHaptics();
        AppDirectories = new InMemoryAppDirectories();
        WebAuthenticator = new InMemoryWebAuthenticator();
        DeepLinks = new InMemoryDeepLinkService();
        MediaPicker = new InMemoryMediaPicker();
        Print = new InMemoryPrintService();

        _services = new RaviaBridgeServices(
            clipboard: Clipboard,
            fileDialog: FileDialog,
            secureStore: SecureStore,
            share: Share,
            notifications: Notifications,
            menuBar: MenuBar,
            trayIcon: TrayIcon,
            haptics: Haptics);
        _services.RegisterOrUpdateDefault<IAppDirectories>(AppDirectories);
        _services.RegisterOrUpdateDefault<IWebAuthenticator>(WebAuthenticator);
        _services.RegisterOrUpdateDefault<IDeepLinkService>(DeepLinks);
        _services.RegisterOrUpdateDefault<IMediaPicker>(MediaPicker);
        _services.RegisterOrUpdateDefault<IPrintService>(Print);
        InitializeLaneDW2();
        InitializeLaneDW3c();
    }

    partial void InitializeLaneDW2();
    partial void InitializeLaneDW3c();

    /// <summary>Strongly typed in-memory clipboard.</summary>
    public InMemoryClipboard Clipboard { get; }

    /// <summary>Strongly typed in-memory file dialog.</summary>
    public InMemoryFileDialog FileDialog { get; }

    /// <summary>Strongly typed in-memory secure store.</summary>
    public InMemorySecureStore SecureStore { get; }

    /// <summary>Strongly typed in-memory share sheet.</summary>
    public InMemoryShare Share { get; }

    /// <summary>Strongly typed in-memory notifications.</summary>
    public InMemoryNotifications Notifications { get; }

    /// <summary>Strongly typed in-memory menu bar.</summary>
    public InMemoryMenuBar MenuBar { get; }

    /// <summary>Strongly typed in-memory tray icon.</summary>
    public InMemoryTrayIcon TrayIcon { get; }

    /// <summary>Strongly typed in-memory haptics feedback double.</summary>
    public InMemoryHaptics Haptics { get; }

    IClipboard IRaviaBridge.Clipboard => _services.Clipboard;
    IFileDialog IRaviaBridge.FileDialog => _services.FileDialog;
    ISecureStore IRaviaBridge.SecureStore => _services.SecureStore;
    IShare IRaviaBridge.Share => _services.Share;
    INotifications IRaviaBridge.Notifications => _services.Notifications;
    IMenuBar IRaviaBridge.MenuBar => _services.MenuBar;
    ITrayIcon IRaviaBridge.TrayIcon => _services.TrayIcon;
    IHaptics IRaviaBridge.Haptics => _services.Haptics;

    /// <inheritdoc />
    public void Dispose() => _services.Dispose();
}
