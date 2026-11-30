namespace Ravia.Bridge;

/// <summary>
/// Platform host context passed to <c>WindowOptions.BridgeFactory</c> when wiring native OS bridge adapters.
/// </summary>
public interface IBridgeHostContext
{
    /// <summary>Native platform window handle (e.g., <c>NSWindow*</c> on macOS, or <c>0</c> headless).</summary>
    nint WindowHandle { get; }

    /// <summary>Native platform content view handle (e.g., <c>NSView*</c> on macOS, or <c>0</c> headless).</summary>
    nint ViewHandle { get; }

    /// <summary>Native platform application handle (e.g., <c>NSApplication*</c> on macOS, or <c>0</c> headless).</summary>
    nint ApplicationHandle { get; }

    /// <summary>Initial application/window title used for synthesized platform menus and defaults.</summary>
    string ApplicationTitle { get; }

    /// <summary>True when the current thread is the owning UI / AppKit main thread.</summary>
    bool IsMainThread { get; }

    /// <summary>
    /// Enqueues <paramref name="action"/> to run at the top level of the host UI event loop
    /// and wakes the sleeping loop cleanly at 0% idle CPU.
    /// </summary>
    void PostMainThreadAction(Action action);

    /// <summary>
    /// Attempts to enqueue <paramref name="action"/> to run on the host UI event loop,
    /// returning <c>false</c> when the host is closing or already disposed.
    /// </summary>
    bool TryPostMainThreadAction(Action action)
    {
        PostMainThreadAction(action);
        return true;
    }

    /// <summary>Cancellation token signaled when the host window is closing or being disposed.</summary>
    CancellationToken ShutdownToken => CancellationToken.None;

    /// <summary>Requests graceful host window shutdown (e.g., wired to macOS <c>Quit Cmd+Q</c>).</summary>
    void RequestClose();

    /// <summary>Returns the current logical window content dimensions in points.</summary>
    void GetLogicalContentSize(out float width, out float height);
}

/// <summary>
/// Zero-reflection, NativeAOT-safe aggregate of all platform OS capabilities exposed on
/// <c>RaviaComponent.Bridge</c> and <c>IComponentHost.Bridge</c>.
/// </summary>
public interface IRaviaBridge
{
    /// <summary>Platform clipboard (zero-GC UTF-8 span + full string helpers).</summary>
    IClipboard Clipboard { get; }

    /// <summary>Native open/save file picker dialogs.</summary>
    IFileDialog FileDialog { get; }

    /// <summary>OS credential / keychain storage.</summary>
    ISecureStore SecureStore { get; }

    /// <summary>Native OS sharing sheet / picker.</summary>
    IShare Share { get; }

    /// <summary>Local OS notifications.</summary>
    INotifications Notifications { get; }

    /// <summary>Native desktop application menu bar.</summary>
    IMenuBar MenuBar { get; }

    /// <summary>Desktop system tray / menu-bar status item.</summary>
    ITrayIcon TrayIcon { get; }

    /// <summary>Platform tactile haptic feedback (0 B GC synchronous impulse).</summary>
    IHaptics Haptics => UnsupportedHaptics.Instance;
}

/// <summary>
/// Thread-safe, zero-reflection, lazy-instantiating <see cref="IRaviaBridge"/> container.
/// Optional capability factories are invoked strictly on first property access so unused OS
/// frameworks are never loaded or allocated, and <see cref="Dispose"/> disposes only services
/// that were actually instantiated.
/// </summary>
public sealed class RaviaBridgeServices : IRaviaBridge, IDisposable
{
    /// <summary>Shared empty bridge returning allocation-free unsupported fallbacks and <see cref="NullClipboard.Instance"/>.</summary>
    public static IRaviaBridge Empty { get; } = new RaviaBridgeServices();

    private readonly Lock _initLock = new();
    private readonly Func<IClipboard>? _clipboardFactory;
    private readonly Func<IFileDialog>? _fileDialogFactory;
    private readonly Func<ISecureStore>? _secureStoreFactory;
    private readonly Func<IShare>? _shareFactory;
    private readonly Func<INotifications>? _notificationsFactory;
    private readonly Func<IMenuBar>? _menuBarFactory;
    private readonly Func<ITrayIcon>? _trayIconFactory;
    private readonly Func<IHaptics>? _hapticsFactory;

    private IClipboard? _clipboard;
    private IFileDialog? _fileDialog;
    private ISecureStore? _secureStore;
    private IShare? _share;
    private INotifications? _notifications;
    private IMenuBar? _menuBar;
    private ITrayIcon? _trayIcon;
    private IHaptics? _haptics;
    private bool _disposed;

    /// <summary>
    /// Creates a <see cref="RaviaBridgeServices"/> container from explicit instances and/or lazy factories.
    /// Any capability omitted defaults to its allocation-free unsupported singleton.
    /// </summary>
    public RaviaBridgeServices(
        IClipboard? clipboard = null,
        Func<IClipboard>? clipboardFactory = null,
        IFileDialog? fileDialog = null,
        Func<IFileDialog>? fileDialogFactory = null,
        ISecureStore? secureStore = null,
        Func<ISecureStore>? secureStoreFactory = null,
        IShare? share = null,
        Func<IShare>? shareFactory = null,
        INotifications? notifications = null,
        Func<INotifications>? notificationsFactory = null,
        IMenuBar? menuBar = null,
        Func<IMenuBar>? menuBarFactory = null,
        ITrayIcon? trayIcon = null,
        Func<ITrayIcon>? trayIconFactory = null,
        IHaptics? haptics = null,
        Func<IHaptics>? hapticsFactory = null)
    {
        _clipboard = clipboard;
        _clipboardFactory = clipboardFactory;
        _fileDialog = fileDialog;
        _fileDialogFactory = fileDialogFactory;
        _secureStore = secureStore;
        _secureStoreFactory = secureStoreFactory;
        _share = share;
        _shareFactory = shareFactory;
        _notifications = notifications;
        _notificationsFactory = notificationsFactory;
        _menuBar = menuBar;
        _menuBarFactory = menuBarFactory;
        _trayIcon = trayIcon;
        _trayIconFactory = trayIconFactory;
        _haptics = haptics;
        _hapticsFactory = hapticsFactory;
    }

    /// <summary>Creates a lightweight bridge wrapping only a custom <paramref name="clipboard"/>.</summary>
    public static RaviaBridgeServices WithClipboard(IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        return new RaviaBridgeServices(clipboard: clipboard);
    }

    /// <inheritdoc />
    public IClipboard Clipboard => GetOrCreate(ref _clipboard, _clipboardFactory, NullClipboard.Instance);

    /// <inheritdoc />
    public IFileDialog FileDialog => GetOrCreate(ref _fileDialog, _fileDialogFactory, UnsupportedFileDialog.Instance);

    /// <inheritdoc />
    public ISecureStore SecureStore => GetOrCreate(ref _secureStore, _secureStoreFactory, UnsupportedSecureStore.Instance);

    /// <inheritdoc />
    public IShare Share => GetOrCreate(ref _share, _shareFactory, UnsupportedShare.Instance);

    /// <inheritdoc />
    public INotifications Notifications => GetOrCreate(ref _notifications, _notificationsFactory, UnsupportedNotifications.Instance);

    /// <inheritdoc />
    public IMenuBar MenuBar => GetOrCreate(ref _menuBar, _menuBarFactory, UnsupportedMenuBar.Instance);

    /// <inheritdoc />
    public ITrayIcon TrayIcon => GetOrCreate(ref _trayIcon, _trayIconFactory, UnsupportedTrayIcon.Instance);

    /// <inheritdoc />
    public IHaptics Haptics => GetOrCreate(ref _haptics, _hapticsFactory, UnsupportedHaptics.Instance);

    /// <summary>Disposes any instantiated bridge services that implement <see cref="IDisposable"/> without triggering uninitialized factories.</summary>
    public void Dispose()
    {
        IClipboard? clipboard;
        IFileDialog? fileDialog;
        ISecureStore? secureStore;
        IShare? share;
        INotifications? notifications;
        IMenuBar? menuBar;
        ITrayIcon? trayIcon;
        IHaptics? haptics;

        lock (_initLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            clipboard = _clipboard;
            fileDialog = _fileDialog;
            secureStore = _secureStore;
            share = _share;
            notifications = _notifications;
            menuBar = _menuBar;
            trayIcon = _trayIcon;
            haptics = _haptics;
            _clipboard = null;
            _fileDialog = null;
            _secureStore = null;
            _share = null;
            _notifications = null;
            _menuBar = null;
            _trayIcon = null;
            _haptics = null;
        }

        DisposeIfOwned(haptics);
        DisposeIfOwned(trayIcon);
        DisposeIfOwned(menuBar);
        DisposeIfOwned(notifications);
        DisposeIfOwned(share);
        DisposeIfOwned(secureStore);
        DisposeIfOwned(fileDialog);
        DisposeIfOwned(clipboard);
    }

    private T GetOrCreate<T>(ref T? slot, Func<T>? factory, T fallback)
        where T : class
    {
        T? existing = Volatile.Read(ref slot);
        if (existing is not null)
        {
            return existing;
        }

        if (factory is null)
        {
            return fallback;
        }

        lock (_initLock)
        {
            if (_disposed)
            {
                return fallback;
            }

            existing = slot;
            if (existing is not null)
            {
                return existing;
            }

            T created = factory() ?? fallback;
            Volatile.Write(ref slot, created);
            return created;
        }
    }

    private static void DisposeIfOwned(object? instance)
    {
        if (instance is IDisposable disposable &&
            !ReferenceEquals(instance, UnsupportedTrayIcon.Instance))
        {
            disposable.Dispose();
        }
    }
}
