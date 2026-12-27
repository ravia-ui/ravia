using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>
/// Platform host context passed to bridge configurators and <c>IRaviaPlugin</c> registrations
/// when wiring native OS adapters.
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

    /// <summary>
    /// Attempts to retrieve a typed platform host extension (such as <see cref="IAppleHostHooks"/>,
    /// <see cref="IDeepLinkHostSource"/>, <c>IAndroidHostHooks</c>, or <c>IExternalTextureHost</c>)
    /// without reflection or host forking.
    /// </summary>
    bool TryGetHostExtension<TExtension>([MaybeNullWhen(false)] out TExtension extension)
        where TExtension : class
    {
        extension = null;
        return false;
    }
}

/// <summary>
/// Optional lookup seam implemented by <see cref="RaviaBridgeServices"/> and <see cref="InMemoryRaviaBridge"/>
/// allowing <c>ComponentHost</c> DI to honor explicit <c>ReplaceBridgeService&lt;T&gt;</c> E2E overrides
/// ahead of user <see cref="IServiceProvider"/> registrations with zero reflection.
/// </summary>
public interface IRaviaBridgeOverrideProvider
{
    /// <summary>
    /// Resolves <paramref name="serviceType"/> only if an explicit override (<c>ReplaceService</c>)
    /// was registered on this bridge.
    /// </summary>
    bool TryGetOverride(Type serviceType, [MaybeNullWhen(false)] out object value);
}

/// <summary>
/// Zero-reflection, NativeAOT-safe aggregate of platform OS capabilities and O(1) generic plugin services
/// exposed on <c>RaviaComponent.Bridge</c> and <c>IComponentHost.Bridge</c>.
/// </summary>
public interface IRaviaBridge
{
    /// <summary>Platform clipboard (zero-GC UTF-8 span + full string helpers).</summary>
    IClipboard Clipboard { get; }

    /// <summary>Native open/save file and directory picker dialogs.</summary>
    IFileDialog FileDialog { get; }

    /// <summary>OS credential / keychain storage.</summary>
    ISecureStore SecureStore { get; }

    /// <summary>Native OS sharing sheet and optional file-manager reveal.</summary>
    IShare Share { get; }

    /// <summary>Local OS notifications.</summary>
    INotifications Notifications { get; }

    /// <summary>Native desktop application menu bar.</summary>
    IMenuBar MenuBar { get; }

    /// <summary>Desktop system tray / menu-bar status item.</summary>
    ITrayIcon TrayIcon { get; }

    /// <summary>Platform tactile haptic feedback (0 B GC synchronous impulse).</summary>
    IHaptics Haptics => UnsupportedHaptics.Instance;

    /// <summary>Platform application storage directories and Apple backup exclusion helpers.</summary>
    IAppDirectories AppDirectories => UnsupportedAppDirectories.Instance;

    /// <summary>Interactive OAuth2 / OIDC PKCE web authentication session capability.</summary>
    IWebAuthenticator WebAuthenticator => UnsupportedWebAuthenticator.Instance;

    /// <summary>Cold-launch and runtime deep-link / Universal Link / App Link observation.</summary>
    IDeepLinkService DeepLinks => UnsupportedDeepLinkService.Instance;

    /// <summary>Photo/video library picker and camera capture capability.</summary>
    IMediaPicker MediaPicker => UnsupportedMediaPicker.Instance;

    /// <summary>Native OS document printing capability.</summary>
    IPrintService Print => UnsupportedPrintService.Instance;

    /// <summary>Native OS URI and file launcher.</summary>
    ILauncher Launcher => UnsupportedLauncher.Instance;

    /// <summary>Native lightweight key-value application preferences.</summary>
    IPreferences Preferences => UnsupportedPreferences.Instance;

    /// <summary>Event-driven OS network connectivity observer.</summary>
    IConnectivity Connectivity => UnsupportedConnectivity.Instance;

    /// <summary>Application bundle metadata and settings UI launcher.</summary>
    IAppInfo AppInfo => UnsupportedAppInfo.Instance;

    /// <summary>Hardware and OS device metadata.</summary>
    IDeviceInfo DeviceInfo => UnsupportedDeviceInfo.Instance;

    /// <summary>Runtime OS permission checker and requester.</summary>
    IPermissions Permissions => UnsupportedPermissions.Instance;

    /// <summary>On-demand OS geolocation queries and listener.</summary>
    IGeolocation Geolocation => UnsupportedGeolocation.Instance;

    /// <summary>On-demand hardware motion and environmental sensors.</summary>
    ISensors Sensors => UnsupportedSensors.Instance;

    /// <summary>Ref-counted display idle sleep prevention.</summary>
    IWakelock Wakelock => UnsupportedWakelock.Instance;

    /// <summary>Native biometric authentication (Touch ID / Face ID / Android BiometricPrompt).</summary>
    IBiometrics Biometrics => UnsupportedBiometrics.Instance;

    /// <summary>Desktop multi-window lifecycle manager.</summary>
    IWindowManager Windows => UnsupportedWindowManager.Instance;

    /// <summary>Live screen-reader accessibility announcer.</summary>
    IAccessibilityAnnouncer AccessibilityAnnouncer => UnsupportedAccessibilityAnnouncer.Instance;

    /// <summary>Cross-platform OS process-death state restoration coordinator.</summary>
    IRestorationState Restoration => UnsupportedRestorationState.Instance;

    /// <summary>Cross-platform OS background task scheduler.</summary>
    IBackgroundTasks BackgroundTasks => UnsupportedBackgroundTasks.Instance;

    /// <summary>Opt-in NativeAOT crash reporter seam (defaults to allocation-free <see cref="NullCrashReporter.Instance"/>).</summary>
    IRaviaCrashReporter CrashReporter => NullCrashReporter.Instance;

    /// <summary>
    /// Attempts to resolve <typeparamref name="TService"/> in O(1) time with 0 B steady-state GC,
    /// zero reflection, and zero boxing.
    /// </summary>
    bool TryGetService<TService>([MaybeNullWhen(false)] out TService service)
        where TService : class
    {
        service = null;
        return false;
    }

    /// <summary>Resolves <typeparamref name="TService"/> in O(1) time or returns <c>null</c> when unregistered.</summary>
    TService? GetService<TService>()
        where TService : class =>
        TryGetService<TService>(out TService? service) ? service : null;

    /// <summary>
    /// Resolves required service <typeparamref name="TService"/> in O(1) time, throwing
    /// <see cref="InvalidOperationException"/> when unregistered.
    /// </summary>
    TService GetRequiredService<TService>()
        where TService : class
    {
        if (TryGetService<TService>(out TService? service))
        {
            return service;
        }

        throw new InvalidOperationException(
            $"Required bridge service '{typeof(TService).FullName}' is not registered on this IRaviaBridge.");
    }
}

/// <summary>
/// Thread-safe, zero-reflection, ARM64-atomic O(1) generic-slot <see cref="IRaviaBridge"/> container.
/// Optional capability factories are invoked strictly on first access so unused OS frameworks are never
/// loaded or allocated, and <see cref="Dispose"/> disposes only instantiated owned services in reverse
/// registration order without touching uninitialized factories or shared <c>Unsupported*</c> singletons.
/// </summary>
public sealed partial class RaviaBridgeServices : IRaviaBridge, IServiceProvider, IRaviaBridgeOverrideProvider, IDisposable
{
    /// <summary>Shared empty bridge returning allocation-free unsupported fallbacks and <see cref="NullClipboard.Instance"/>.</summary>
    public static IRaviaBridge Empty { get; } = new RaviaBridgeServices();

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
        SeedBuiltIn(clipboard, clipboardFactory);
        SeedBuiltIn(fileDialog, fileDialogFactory);
        SeedBuiltIn(secureStore, secureStoreFactory);
        SeedBuiltIn(share, shareFactory);
        SeedBuiltIn(notifications, notificationsFactory);
        SeedBuiltIn(menuBar, menuBarFactory);
        SeedBuiltIn(trayIcon, trayIconFactory);
        SeedBuiltIn(haptics, hapticsFactory);
    }

    /// <summary>Creates a lightweight bridge wrapping only a custom <paramref name="clipboard"/>.</summary>
    public static RaviaBridgeServices WithClipboard(IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        return new RaviaBridgeServices(clipboard: clipboard);
    }

    /// <inheritdoc />
    public IClipboard Clipboard => GetBuiltIn<IClipboard>(NullClipboard.Instance);

    /// <inheritdoc />
    public IFileDialog FileDialog => GetBuiltIn<IFileDialog>(UnsupportedFileDialog.Instance);

    /// <inheritdoc />
    public ISecureStore SecureStore => GetBuiltIn<ISecureStore>(UnsupportedSecureStore.Instance);

    /// <inheritdoc />
    public IShare Share => GetBuiltIn<IShare>(UnsupportedShare.Instance);

    /// <inheritdoc />
    public INotifications Notifications => GetBuiltIn<INotifications>(UnsupportedNotifications.Instance);

    /// <inheritdoc />
    public IMenuBar MenuBar => GetBuiltIn<IMenuBar>(UnsupportedMenuBar.Instance);

    /// <inheritdoc />
    public ITrayIcon TrayIcon => GetBuiltIn<ITrayIcon>(UnsupportedTrayIcon.Instance);

    /// <inheritdoc />
    public IHaptics Haptics => GetBuiltIn<IHaptics>(UnsupportedHaptics.Instance);

    /// <inheritdoc />
    public IAppDirectories AppDirectories => GetBuiltIn<IAppDirectories>(UnsupportedAppDirectories.Instance);

    /// <inheritdoc />
    public IWebAuthenticator WebAuthenticator => GetBuiltIn<IWebAuthenticator>(UnsupportedWebAuthenticator.Instance);

    /// <inheritdoc />
    public IDeepLinkService DeepLinks => GetBuiltIn<IDeepLinkService>(UnsupportedDeepLinkService.Instance);

    /// <inheritdoc />
    public IMediaPicker MediaPicker => GetBuiltIn<IMediaPicker>(UnsupportedMediaPicker.Instance);

    /// <inheritdoc />
    public IPrintService Print => GetBuiltIn<IPrintService>(UnsupportedPrintService.Instance);

    /// <inheritdoc />
    public ILauncher Launcher => GetBuiltIn<ILauncher>(UnsupportedLauncher.Instance);

    /// <inheritdoc />
    public IPreferences Preferences => GetBuiltIn<IPreferences>(UnsupportedPreferences.Instance);

    /// <inheritdoc />
    public IConnectivity Connectivity => GetBuiltIn<IConnectivity>(UnsupportedConnectivity.Instance);

    /// <inheritdoc />
    public IAppInfo AppInfo => GetBuiltIn<IAppInfo>(UnsupportedAppInfo.Instance);

    /// <inheritdoc />
    public IDeviceInfo DeviceInfo => GetBuiltIn<IDeviceInfo>(UnsupportedDeviceInfo.Instance);

    /// <inheritdoc />
    public IPermissions Permissions => GetBuiltIn<IPermissions>(UnsupportedPermissions.Instance);

    /// <inheritdoc />
    public IGeolocation Geolocation => GetBuiltIn<IGeolocation>(UnsupportedGeolocation.Instance);

    /// <inheritdoc />
    public ISensors Sensors => GetBuiltIn<ISensors>(UnsupportedSensors.Instance);

    /// <inheritdoc />
    public IWakelock Wakelock => GetBuiltIn<IWakelock>(UnsupportedWakelock.Instance);

    /// <inheritdoc />
    public IBiometrics Biometrics => GetBuiltIn<IBiometrics>(UnsupportedBiometrics.Instance);

    /// <inheritdoc />
    public IWindowManager Windows => GetBuiltIn<IWindowManager>(UnsupportedWindowManager.Instance);

    /// <inheritdoc />
    public IAccessibilityAnnouncer AccessibilityAnnouncer => GetBuiltIn<IAccessibilityAnnouncer>(UnsupportedAccessibilityAnnouncer.Instance);

    /// <inheritdoc />
    public IRestorationState Restoration => GetBuiltIn<IRestorationState>(UnsupportedRestorationState.Instance);

    /// <inheritdoc />
    public IBackgroundTasks BackgroundTasks => GetBuiltIn<IBackgroundTasks>(UnsupportedBackgroundTasks.Instance);

    /// <inheritdoc />
    public IRaviaCrashReporter CrashReporter => GetBuiltIn<IRaviaCrashReporter>(NullCrashReporter.Instance);

    private void SeedBuiltIn<TService>(TService? instance, Func<TService>? factory)
        where TService : class
    {
        if (instance is not null)
        {
            RegisterOrUpdateDefault(instance, ownsLifetime: true);
        }
        else if (factory is not null)
        {
            RegisterOrUpdateDefault(factory, ownsLifetime: true);
        }
    }

    private static object? TryReadBuiltInProperty(IRaviaBridge bridge, Type serviceType)
    {
        if (serviceType == typeof(IClipboard)) return bridge.Clipboard;
        if (serviceType == typeof(IFileDialog)) return bridge.FileDialog;
        if (serviceType == typeof(ISecureStore)) return bridge.SecureStore;
        if (serviceType == typeof(IShare)) return bridge.Share;
        if (serviceType == typeof(INotifications)) return bridge.Notifications;
        if (serviceType == typeof(IMenuBar)) return bridge.MenuBar;
        if (serviceType == typeof(ITrayIcon)) return bridge.TrayIcon;
        if (serviceType == typeof(IHaptics)) return bridge.Haptics;
        if (serviceType == typeof(IAppDirectories)) return bridge.AppDirectories;
        if (serviceType == typeof(IWebAuthenticator)) return bridge.WebAuthenticator;
        if (serviceType == typeof(IDeepLinkService)) return bridge.DeepLinks;
        if (serviceType == typeof(IMediaPicker)) return bridge.MediaPicker;
        if (serviceType == typeof(IPrintService)) return bridge.Print;
        if (serviceType == typeof(ILauncher)) return bridge.Launcher;
        if (serviceType == typeof(IPreferences)) return bridge.Preferences;
        if (serviceType == typeof(IConnectivity)) return bridge.Connectivity;
        if (serviceType == typeof(IAppInfo)) return bridge.AppInfo;
        if (serviceType == typeof(IDeviceInfo)) return bridge.DeviceInfo;
        if (serviceType == typeof(IPermissions)) return bridge.Permissions;
        if (serviceType == typeof(IGeolocation)) return bridge.Geolocation;
        if (serviceType == typeof(ISensors)) return bridge.Sensors;
        if (serviceType == typeof(IWakelock)) return bridge.Wakelock;
        if (serviceType == typeof(IBiometrics)) return bridge.Biometrics;
        if (serviceType == typeof(IWindowManager)) return bridge.Windows;
        if (serviceType == typeof(IAccessibilityAnnouncer)) return bridge.AccessibilityAnnouncer;
        if (serviceType == typeof(IRestorationState)) return bridge.Restoration;
        if (serviceType == typeof(IBackgroundTasks)) return bridge.BackgroundTasks;
        if (serviceType == typeof(IRaviaCrashReporter)) return bridge.CrashReporter;
        return null;
    }
}
